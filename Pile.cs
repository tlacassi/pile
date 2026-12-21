// Pile : la pile "Téléchargements" du Dock macOS, pour Windows.
// Aucun accès réseau, aucun hook clavier, aucune écriture dans le registre.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Pile")]
[assembly: AssemblyProduct("Pile")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace Pile
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string folder = Arg(args, "--folder") ?? Native.DownloadsPath();
            string shot = Arg(args, "--shot");
            if (shot != null) { new StackForm(folder) { ForceLight = args.Contains("--light") ? (bool?)true : null }.Shot(shot, Arg(args, "--mode")); return; }

            bool first;
            using (var mutex = new Mutex(true, @"Local\Pile.instance", out first))
            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Pile.toggle"))
            {
                if (!first)
                {
                    // Une instance tourne déjà : on lui cède le premier plan et on lui demande de s'ouvrir.
                    Native.AllowSetForegroundWindow(-1);
                    signal.Set();
                    return;
                }
                var form = new StackForm(folder);
                IntPtr force = form.Handle;
                var listener = new Thread(delegate()
                {
                    while (true)
                    {
                        signal.WaitOne();
                        form.BeginInvoke((Action)form.Toggle);
                    }
                });
                listener.IsBackground = true;
                listener.Start();
                form.BeginInvoke((Action)form.Toggle);
                Application.Run();
            }
        }

        static string Arg(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }

    class Item
    {
        public string Path;
        public string Name;
        public DateTime Added;
        public Bitmap Thumb;
    }

    class PreviewForm : Form
    {
        static readonly string[] Images = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };
        static readonly string[] Texts = { ".txt", ".log", ".md", ".json", ".csv", ".xml", ".ini", ".yml", ".yaml",
            ".cs", ".py", ".js", ".ts", ".c", ".h", ".cpp", ".ps1", ".sh", ".bat", ".cmd", ".toml", ".sql", ".gcode" };

        readonly StackForm owner;
        readonly Label title = new Label();
        readonly Panel body = new Panel();
        Native.IPreviewHandler handler;
        Image image;
        string shown;

        public PreviewForm(StackForm owner)
        {
            this.owner = owner;
            Owner = owner;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Text = "Aperçu";
            Padding = new Padding(8);
            title.Dock = DockStyle.Top;
            title.Height = 34;
            title.UseCompatibleTextRendering = false;
            title.Font = new Font(Theme.TitleFamily, 10.5f);
            title.TextAlign = ContentAlignment.MiddleCenter;
            title.AutoEllipsis = true;
            title.UseMnemonic = false;
            body.Dock = DockStyle.Fill;
            Controls.Add(body);
            Controls.Add(title);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x80; return p; }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            return owner.HandleKey(keyData) || base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            owner.CheckFocusLater();
        }

        public void ShowFor(Item item)
        {
            if (Visible && shown == item.Path) return;
            Clear();
            shown = item.Path;
            var area = Screen.FromControl(owner).WorkingArea;
            Size = new Size(area.Width * 55 / 100, area.Height * 75 / 100);
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
            title.Text = item.Name;
            var theme = owner.Theme;
            BackColor = theme.Back;
            ForeColor = theme.Text;
            theme.Apply(Handle, false);
            if (!Visible) Show();
            BringToFront();
            Fill(item);
        }

        void Fill(Item item)
        {
            string ext = Path.GetExtension(item.Path).ToLowerInvariant();
            try
            {
                if (Images.Contains(ext))
                {
                    // Copie en mémoire pour ne pas verrouiller le fichier.
                    image = Image.FromStream(new MemoryStream(File.ReadAllBytes(item.Path)));
                    AddPicture(image);
                    return;
                }
                if (Texts.Contains(ext))
                {
                    var box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
                        Font = new Font("Cascadia Mono", 10f), BorderStyle = BorderStyle.None, BackColor = owner.Theme.Back, ForeColor = owner.Theme.Text };
                    var buffer = new char[60000];
                    using (var reader = new StreamReader(item.Path))
                    {
                        int n = reader.ReadBlock(buffer, 0, buffer.Length);
                        box.Text = new string(buffer, 0, n).Replace("\r\n", "\n").Replace("\n", "\r\n");
                    }
                    box.Select(0, 0);
                    body.Controls.Add(box);
                    return;
                }
                // PDF, Office, vidéo... : le même module d'aperçu que l'Explorateur.
                if (File.Exists(item.Path))
                {
                    handler = Native.StartPreview(item.Path, body.Handle, body.ClientRectangle);
                    if (handler != null) return;
                }
            }
            catch (Exception ex)
            {
                // Fichier illisible ou module d'aperçu défaillant : on retombe sur la miniature.
                System.Diagnostics.Debug.WriteLine(ex);
            }
            image = Native.Thumbnail(item.Path, 512);
            AddPicture(image);
        }

        void AddPicture(Image picture)
        {
            if (picture == null) return;
            body.Controls.Add(new PictureBox { Dock = DockStyle.Fill, Image = picture,
                SizeMode = picture.Width > body.Width || picture.Height > body.Height ? PictureBoxSizeMode.Zoom : PictureBoxSizeMode.CenterImage });
        }

        void Clear()
        {
            if (handler != null)
            {
                try { handler.Unload(); Marshal.FinalReleaseComObject(handler); }
                catch (COMException) { }
                handler = null;
            }
            while (body.Controls.Count > 0) body.Controls[0].Dispose();
            if (image != null) { image.Dispose(); image = null; }
            shown = null;
        }

        public void Close_()
        {
            // Rendre le focus au panneau avant de masquer l'aperçu, sinon Windows peut activer une autre application.
            var fg = Native.GetForegroundWindow();
            if (Visible && owner.Visible && (fg == Handle || Native.GetAncestor(fg, 3) == Handle)) owner.Activate();
            Clear();
            Hide();
        }
    }

    class ThumbLoader
    {
        readonly Queue<Item> queue = new Queue<Item>();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly StackForm form;
        readonly int size;
        public bool Synchronous;

        public ThumbLoader(StackForm form, int size)
        {
            this.form = form;
            this.size = size;
            var thread = new Thread(Work);
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        public void Add(Item item)
        {
            if (Synchronous) { form.ThumbReady(item, Native.Thumbnail(item.Path, size)); return; }
            lock (queue) queue.Enqueue(item);
            wake.Set();
        }

        void Work()
        {
            while (true)
            {
                Item item = null;
                lock (queue) if (queue.Count > 0) item = queue.Dequeue();
                if (item == null) { wake.WaitOne(); continue; }
                var bmp = Native.Thumbnail(item.Path, size);
                if (bmp != null) form.BeginInvoke((Action)delegate { form.ThumbReady(item, bmp); });
            }
        }
    }

    static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hwnd, int flags);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fx, int fy, int rop);
        [DllImport("user32.dll")] public static extern bool SystemParametersInfo(int action, int param, ref int value, int flags);
        [StructLayout(LayoutKind.Sequential)] public struct MARGINS { public int left, right, top, bottom; }
        [DllImport("dwmapi.dll")] public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);
        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, out DIBSECTION d);

        [DllImport("shell32.dll")]
        static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, int flags, IntPtr token, out IntPtr path);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr bc, [MarshalAs(UnmanagedType.LPStruct)] Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out object item);

        [DllImport("shell32.dll", PreserveSig = false)]
        static extern void SHDoDragDrop(IntPtr hwnd, System.Runtime.InteropServices.ComTypes.IDataObject data, IntPtr source, int effects, out int effect);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int AssocQueryString(int flags, int str, string assoc, string extra, System.Text.StringBuilder output, ref int length);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateStreamOnFileEx(string path, int mode, int attributes, bool create, IntPtr template, out IStream stream);

        [DllImport("ole32.dll")]
        static extern int CoCreateInstance([MarshalAs(UnmanagedType.LPStruct)] Guid clsid, IntPtr outer, int context,
            [MarshalAs(UnmanagedType.LPStruct)] Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object instance);

        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int type, width, height, widthBytes; public short planes, bpp; public IntPtr bits; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER
        { public int size, width, height; public short planes, bpp; public int compression, sizeImage, x, y, used, important; }
        [StructLayout(LayoutKind.Sequential)] struct DIBSECTION
        { public BITMAP bm; public BITMAPINFOHEADER header; public int f0, f1, f2; public IntPtr section; public int offset; }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbitmap); }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr bc, [MarshalAs(UnmanagedType.LPStruct)] Guid handler, [MarshalAs(UnmanagedType.LPStruct)] Guid iid,
                [MarshalAs(UnmanagedType.Interface)] out object result);
        }

        [ComImport, Guid("8895b1c6-b41f-4c1c-a562-0d564250836f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IPreviewHandler
        {
            void SetWindow(IntPtr hwnd, ref RECT rect);
            void SetRect(ref RECT rect);
            void DoPreview();
            void Unload();
            void SetFocus();
            void QueryFocus(out IntPtr hwnd);
            [PreserveSig] int TranslateAccelerator(IntPtr msg);
        }

        [ComImport, Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IInitializeWithStream { void Initialize(IStream stream, int mode); }

        [ComImport, Guid("b7d14566-0509-4cce-a71f-0a554233bd9b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IInitializeWithFile { void Initialize([MarshalAs(UnmanagedType.LPWStr)] string path, int mode); }

        public static string DownloadsPath()
        {
            IntPtr p;
            Marshal.ThrowExceptionForHR(SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out p));
            try { return Marshal.PtrToStringUni(p); }
            finally { Marshal.FreeCoTaskMem(p); }
        }

        public static Bitmap Thumbnail(string path, int size)
        {
            try
            {
                object item;
                SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out item);
                IntPtr h;
                int hr = ((IShellItemImageFactory)item).GetImage(new SIZE { cx = size, cy = size }, 0, out h);
                Marshal.ReleaseComObject(item);
                if (hr != 0) return null;
                try { return FromHBitmap(h); }
                finally { DeleteObject(h); }
            }
            catch (COMException) { return null; }
            catch (IOException) { return null; }
        }

        // Image.FromHbitmap perd la transparence : on relit les pixels nous-mêmes.
        static Bitmap FromHBitmap(IntPtr h)
        {
            DIBSECTION d;
            if (GetObject(h, Marshal.SizeOf(typeof(DIBSECTION)), out d) == 0 || d.bm.bpp != 32 || d.bm.bits == IntPtr.Zero)
                return Image.FromHbitmap(h);
            int w = d.bm.width, height = d.bm.height, stride = d.bm.widthBytes;
            var pixels = new byte[stride * height];
            Marshal.Copy(d.bm.bits, pixels, 0, pixels.Length);
            bool alpha = false;
            for (int i = 3; i < pixels.Length; i += 4) if (pixels[i] != 0) { alpha = true; break; }
            var bmp = new Bitmap(w, height, alpha ? PixelFormat.Format32bppPArgb : PixelFormat.Format32bppRgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, height), ImageLockMode.WriteOnly, bmp.PixelFormat);
            for (int y = 0; y < height; y++)
            {
                int source = d.header.height > 0 ? height - 1 - y : y;
                Marshal.Copy(pixels, source * stride, IntPtr.Add(data.Scan0, y * data.Stride), w * 4);
            }
            bmp.UnlockBits(data);
            return bmp;
        }

        // Glisser-déposer natif : l'objet fourni par le shell donne aussi l'image fantôme sous le curseur.
        public static void DragFile(IntPtr hwnd, string path)
        {
            object item, data;
            SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItem).GUID, out item);
            ((IShellItem)item).BindToHandler(IntPtr.Zero, new Guid("B8C0BD9F-ED24-455c-83E6-D5390C4FE8C4"),
                typeof(System.Runtime.InteropServices.ComTypes.IDataObject).GUID, out data);
            int effect;
            SHDoDragDrop(hwnd, (System.Runtime.InteropServices.ComTypes.IDataObject)data, IntPtr.Zero, 1 | 2 | 4, out effect);
        }

        public static IPreviewHandler StartPreview(string path, IntPtr window, Rectangle area)
        {
            var clsid = new System.Text.StringBuilder(64);
            int length = clsid.Capacity;
            if (AssocQueryString(0, 16, Path.GetExtension(path), "{8895b1c6-b41f-4c1c-a562-0d564250836f}", clsid, ref length) != 0) return null;
            object instance;
            if (CoCreateInstance(new Guid(clsid.ToString()), IntPtr.Zero, 4 | 1, typeof(IPreviewHandler).GUID, out instance) != 0) return null;
            var withStream = instance as IInitializeWithStream;
            if (withStream != null)
            {
                IStream stream;
                Marshal.ThrowExceptionForHR(SHCreateStreamOnFileEx(path, 0x20, 0, false, IntPtr.Zero, out stream));
                withStream.Initialize(stream, 0);
            }
            else
            {
                var withFile = instance as IInitializeWithFile;
                if (withFile == null) return null;
                withFile.Initialize(path, 0);
            }
            var handler = (IPreviewHandler)instance;
            var rect = new RECT { left = area.Left, top = area.Top, right = area.Right, bottom = area.Bottom };
            handler.SetWindow(window, ref rect);
            handler.DoPreview();
            return handler;
        }
    }
}
