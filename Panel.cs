// Le panneau, en mode "pile" (colonne, le plus récent en bas) ou "grille".
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Pile
{
    class StackForm : Form
    {
        const int Columns = 5, GridRows = 4, ListRows = 9, MaxItems = 60;
        static readonly string[] Partial = { ".crdownload", ".part", ".partial", ".tmp", ".opdownload" };
        static readonly string SettingsFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Pile\mode.txt");

        readonly string folder;
        readonly float scale;
        readonly int cellW, cellH, rowH, pad, header, footer;
        readonly Font font, small, title, icons;
        readonly PreviewForm preview;
        readonly ThumbLoader loader;
        readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();
        readonly System.Windows.Forms.Timer slide = new System.Windows.Forms.Timer { Interval = 10 };
        List<Item> items = new List<Item>();
        public Theme Theme;
        public bool? ForceLight;
        bool list = true;
        int scroll, hover = -1, down = -1, targetTop;
        DateTime slideStart;
        Point downAt, lastMouse, anchor;
        bool dragging, menuOpen;
        DateTime hiddenOnTaskbar = DateTime.MinValue;

        public StackForm(string folder)
        {
            this.folder = folder;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            cellW = S(108); cellH = S(116); rowH = S(52); pad = S(12); header = S(48); footer = S(48);
            font = new Font(Theme.TextFamily, 9f);
            small = new Font(Theme.TextFamily, 8f);
            title = new Font(Theme.TitleFamily, 10.5f);
            icons = new Font(Theme.IconFamily, 11f);
            try { list = File.ReadAllText(SettingsFile).Trim() != "grille"; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Theme = Theme.Current(null);
            Text = "Pile";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            preview = new PreviewForm(this);
            loader = new ThumbLoader(this, S(72));
            slide.Tick += Slide;
        }

        int S(int v) { return (int)Math.Round(v * scale); }

        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x80; return p; } // hors Alt+Tab
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // Changement de thème, de couleur ou de transparence pendant que le panneau est ouvert.
            if ((m.Msg == 0x001A || m.Msg == 0x0320) && Visible) Restyle();
        }

        void Restyle()
        {
            Theme = Theme.Current(ForceLight);
            Theme.Apply(Handle, true);
            Invalidate();
        }

        // ---------- Ouverture et fermeture ----------

        public void Toggle()
        {
            if (Visible) { Dismiss(); return; }
            // Recliquer sur l'icône de la barre ferme le panneau (perte de focus) puis relance l'exe : ne pas rouvrir.
            if ((DateTime.UtcNow - hiddenOnTaskbar).TotalMilliseconds < 700) return;
            Theme = Theme.Current(ForceLight);
            anchor = Cursor.Position;
            Reload();
            Place();
            targetTop = Top;
            if (Theme.Animations) Top += S(24);
            Theme.Apply(Handle, true);
            Show();
            Activate();
            Native.SetForegroundWindow(Handle);
            if (Theme.Animations) { slideStart = DateTime.UtcNow; slide.Start(); }
        }

        void Slide(object sender, EventArgs e)
        {
            double t = Math.Min(1, (DateTime.UtcNow - slideStart).TotalMilliseconds / 170);
            Top = targetTop + (int)(S(24) * Math.Pow(1 - t, 3));
            if (t >= 1) slide.Stop();
        }

        // Taille selon le mode, posée au-dessus de la barre des tâches près de l'endroit cliqué.
        void Place()
        {
            var area = Screen.FromPoint(anchor).WorkingArea;
            if (list)
            {
                int rows = Math.Max(3, Math.Min(ListRows, items.Count));
                rows = Math.Min(rows, (area.Height - header - footer - 3 * pad) / rowH);
                ClientSize = new Size(S(340), header + rows * rowH + footer);
            }
            else ClientSize = new Size(Columns * cellW + 2 * pad, header + GridRows * cellH + footer);
            int x = Math.Max(area.Left + pad, Math.Min(anchor.X - Width / 2, area.Right - Width - pad));
            Location = new Point(x, area.Bottom - Height - pad);
        }

        void SetMode(bool asList)
        {
            if (list == asList) return;
            list = asList;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile));
                File.WriteAllText(SettingsFile, list ? "pile" : "grille");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            slide.Stop();
            scroll = 0;
            preview.Close_();
            Place();
            Invalidate();
        }

        public void Dismiss()
        {
            slide.Stop();
            preview.Close_();
            var cursor = Cursor.Position;
            if (!Screen.FromPoint(cursor).WorkingArea.Contains(cursor)) hiddenOnTaskbar = DateTime.UtcNow;
            down = -1;
            Hide();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            CheckFocusLater();
        }

        public void CheckFocusLater()
        {
            if (!IsHandleCreated) return;
            BeginInvoke((Action)delegate
            {
                if (dragging || menuOpen || !Visible) return;
                IntPtr fg = Native.GetForegroundWindow();
                IntPtr root = fg == IntPtr.Zero ? fg : Native.GetAncestor(fg, 3);
                if (root == Handle || (preview.IsHandleCreated && (fg == preview.Handle || root == preview.Handle))) return;
                Dismiss();
            });
        }

        // ---------- Contenu ----------

        void Reload()
        {
            var found = new List<Item>();
            try
            {
                foreach (var info in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                {
                    if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    if (Partial.Contains(info.Extension.ToLowerInvariant())) continue;
                    found.Add(new Item { Path = info.FullName, Name = info.Name, Added = info.CreationTimeUtc });
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            items = found.OrderByDescending(i => i.Added).Take(MaxItems).ToList();
            foreach (var item in items)
                if (!cache.TryGetValue(Key(item), out item.Thumb)) loader.Add(item);
            scroll = 0;
            hover = items.Count > 0 ? 0 : -1;
            lastMouse = Cursor.Position;
            Invalidate();
        }

        static string Key(Item i) { return i.Path + "|" + i.Added.Ticks; }

        public void ThumbReady(Item item, Bitmap thumb)
        {
            item.Thumb = thumb;
            cache[Key(item)] = thumb;
            Invalidate();
        }

        static string Ago(DateTime utc)
        {
            var date = utc.ToLocalTime();
            var span = DateTime.Now - date;
            if (span.TotalMinutes < 1) return "À l'instant";
            if (span.TotalHours < 1) return "Il y a " + (int)span.TotalMinutes + " min";
            if (date.Date == DateTime.Today) return "Aujourd'hui à " + date.ToString("HH:mm");
            if (date.Date == DateTime.Today.AddDays(-1)) return "Hier à " + date.ToString("HH:mm");
            return date.ToString("d MMMM yyyy");
        }

        // ---------- Géométrie ----------

        Rectangle Content { get { return new Rectangle(0, header, ClientSize.Width, ClientSize.Height - header - footer); } }

        Rectangle Cell(int i)
        {
            if (list) return new Rectangle(pad / 2, Content.Bottom - (i + 1) * rowH + scroll, ClientSize.Width - pad, rowH);
            return new Rectangle(pad + (i % Columns) * cellW, header + (i / Columns) * cellH - scroll, cellW, cellH);
        }

        int ContentHeight { get { return list ? items.Count * rowH : (items.Count + Columns - 1) / Columns * cellH; } }
        int MaxScroll { get { return Math.Max(0, ContentHeight - Content.Height); } }

        Rectangle ListButton { get { return new Rectangle(ClientSize.Width - pad - S(68), S(9), S(32), S(30)); } }
        Rectangle GridButton { get { return new Rectangle(ClientSize.Width - pad - S(32), S(9), S(32), S(30)); } }
        Rectangle FolderButton { get { return new Rectangle(pad, ClientSize.Height - footer + S(8), S(230), footer - S(16)); } }

        int HitTest(Point p)
        {
            if (!Content.Contains(p)) return -1;
            for (int i = 0; i < items.Count; i++)
                if (Cell(i).Contains(p)) return i;
            return -1;
        }

        // ---------- Dessin ----------

        // Sur le fond acrylique, le canal alpha doit arriver jusqu'à l'écran : on dessine dans une image
        // puis on la recopie avec GDI. Les textes passent par GDI+ pour la même raison.
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var buffer = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(buffer)) Render(g, Theme.Transparency);
                IntPtr bitmap = buffer.GetHbitmap(Color.FromArgb(0));
                IntPtr target = e.Graphics.GetHdc();
                IntPtr memory = Native.CreateCompatibleDC(target);
                IntPtr old = Native.SelectObject(memory, bitmap);
                Native.BitBlt(target, 0, 0, buffer.Width, buffer.Height, memory, 0, 0, 0x00CC0020);
                Native.SelectObject(memory, old);
                Native.DeleteDC(memory);
                Native.DeleteObject(bitmap);
                e.Graphics.ReleaseHdc(target);
            }
        }

        void Render(Graphics g, bool glass)
        {
            var t = Theme;
            g.Clear(glass ? Color.Transparent : t.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            using (var text = new SolidBrush(t.Text))
            using (var sub = new SolidBrush(t.SubText))
            using (var one = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center })
            using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (var two = new StringFormat(StringFormatFlags.LineLimit) { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
            {
                g.DrawString("Téléchargements", title, text, new RectangleF(pad + S(4), 0, S(220), header), one);
                ToggleButton(g, ListButton, "", list, text, mid);
                ToggleButton(g, GridButton, "", !list, text, mid);

                g.SetClip(Content);
                for (int i = 0; i < items.Count; i++)
                {
                    var r = Cell(i);
                    if (r.Bottom < header || r.Top > Content.Bottom) continue;
                    if (i == hover) Theme.Fill(g, t.Hover, Rectangle.Inflate(r, -S(2), -S(2)), S(6));
                    var name = i == hover && t.HighContrast ? SystemBrushes.HighlightText : text;
                    if (list)
                    {
                        DrawThumb(g, items[i].Thumb, new Rectangle(r.X + S(10), r.Y + S(6), S(40), r.Height - S(12)));
                        g.DrawString(items[i].Name, font, name, new RectangleF(r.X + S(60), r.Y + S(7), r.Width - S(68), S(20)), one);
                        g.DrawString(Ago(items[i].Added), small, i == hover && t.HighContrast ? name : sub,
                            new RectangleF(r.X + S(60), r.Y + S(27), r.Width - S(68), S(18)), one);
                    }
                    else
                    {
                        DrawThumb(g, items[i].Thumb, new Rectangle(r.X + (r.Width - S(64)) / 2, r.Y + S(10), S(64), S(64)));
                        g.DrawString(items[i].Name, font, name, new RectangleF(r.X + S(6), r.Y + S(78), r.Width - S(12), S(36)), two);
                    }
                }
                if (items.Count == 0) g.DrawString("Aucun fichier", font, sub, Content, mid);
                g.ResetClip();

                if (MaxScroll > 0)
                {
                    float track = Content.Height - S(8);
                    float size = Math.Max(S(24), track * Content.Height / ContentHeight);
                    float at = (list ? MaxScroll - scroll : scroll) * (track - size) / MaxScroll;
                    Theme.Fill(g, Color.FromArgb(110, t.SubText), new RectangleF(ClientSize.Width - S(6), header + S(4) + at, S(3), size), S(3) / 2f);
                }

                var bottom = new Rectangle(0, ClientSize.Height - footer, ClientSize.Width, footer);
                using (var band = new SolidBrush(t.Footer)) g.FillRectangle(band, bottom);
                using (var line = new Pen(t.Stroke)) g.DrawLine(line, 0, bottom.Top, ClientSize.Width, bottom.Top);
                var button = FolderButton;
                bool over = button.Contains(PointToClient(Cursor.Position));
                if (over) Theme.Fill(g, t.Hover, button, S(4));
                var label = over && t.HighContrast ? SystemBrushes.HighlightText : text;
                g.DrawString("", icons, label, new RectangleF(button.X + S(6), button.Y, S(24), button.Height), mid);
                g.DrawString("Ouvrir dans l'Explorateur", font, label, new RectangleF(button.X + S(34), button.Y, button.Width - S(34), button.Height), one);
            }
        }

        void ToggleButton(Graphics g, Rectangle r, string glyph, bool active, Brush text, StringFormat mid)
        {
            bool over = r.Contains(PointToClient(Cursor.Position));
            if (active || over) Theme.Fill(g, Theme.Selected, r, S(4));
            var brush = Theme.HighContrast && (active || over) ? SystemBrushes.HighlightText : text;
            g.DrawString(glyph, icons, brush, r, mid);
            if (active) Theme.Fill(g, Theme.Accent, new RectangleF(r.X + r.Width / 2f - S(8), r.Bottom - S(3), S(16), S(3)), S(3) / 2f);
        }

        void DrawThumb(Graphics g, Bitmap thumb, Rectangle box)
        {
            if (thumb == null) return;
            float k = Math.Min(1f, Math.Min((float)box.Width / thumb.Width, (float)box.Height / thumb.Height));
            int w = Math.Max(1, (int)(thumb.Width * k)), h = Math.Max(1, (int)(thumb.Height * k));
            g.DrawImage(thumb, box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
        }

        // ---------- Souris et clavier ----------

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int delta = e.Delta * (list ? rowH : cellH) / 120;
            scroll = Math.Max(0, Math.Min(MaxScroll, scroll + (list ? delta : -delta / 2)));
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            down = HitTest(e.Location);
            downAt = e.Location;
            if (down >= 0) Select(down, false);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && down >= 0 && !dragging)
            {
                var slack = SystemInformation.DragSize;
                if (Math.Abs(e.X - downAt.X) > slack.Width || Math.Abs(e.Y - downAt.Y) > slack.Height) Drag(items[down]);
                return;
            }
            // Un panneau qui s'ouvre sous une souris immobile ne doit pas changer la sélection.
            if (Cursor.Position == lastMouse) return;
            lastMouse = Cursor.Position;
            int hit = HitTest(e.Location);
            if (hit >= 0) Select(hit, false);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            int hit = HitTest(e.Location);
            if (e.Button == MouseButtons.Left)
            {
                if (hit >= 0 && hit == down) Open(items[hit].Path);
                else if (ListButton.Contains(e.Location)) SetMode(true);
                else if (GridButton.Contains(e.Location)) SetMode(false);
                else if (FolderButton.Contains(e.Location)) Open(folder);
            }
            down = -1;
            if (e.Button == MouseButtons.Right) ShowMenu(hit, e.Location);
        }

        void ShowMenu(int hit, Point at)
        {
            var menu = new ContextMenuStrip { Renderer = new MenuRenderer(Theme), ShowImageMargin = false, Font = font, Padding = new Padding(0, S(4), 0, S(4)) };
            Action<string, Action> add = delegate(string label, Action action)
            {
                menu.Items.Add(new ToolStripMenuItem(label, null, delegate { action(); }) { Padding = new Padding(S(6), S(5), S(6), S(5)) });
            };
            if (hit >= 0)
            {
                var item = items[hit];
                add("Ouvrir", () => Open(item.Path));
                add("Aperçu (Espace)", () => preview.ShowFor(item));
                add("Afficher dans le dossier", () => Run("explorer.exe", "/select,\"" + item.Path + "\""));
                add("Copier", () =>
                {
                    var files = new System.Collections.Specialized.StringCollection();
                    files.Add(item.Path);
                    Clipboard.SetFileDropList(files);
                });
                menu.Items.Add(new ToolStripSeparator());
            }
            add(list ? "Affichage en grille" : "Affichage en pile", () => SetMode(!list));
            add("Quitter Pile", Application.Exit);
            menuOpen = true;
            menu.Closed += delegate { menuOpen = false; CheckFocusLater(); };
            Theme.Apply(menu.Handle, false);
            menu.Show(this, at);
        }

        void Drag(Item item)
        {
            dragging = true;
            down = -1;
            preview.Close_();
            try { Native.DragFile(Handle, item.Path); }
            catch (COMException) { }
            catch (FileNotFoundException) { }
            finally { dragging = false; }
            // Comme sur macOS : une fois le fichier déposé, le panneau se ferme.
            if (!Bounds.Contains(Cursor.Position)) Dismiss();
        }

        void Select(int i, bool reveal)
        {
            if (i == hover) return;
            hover = i;
            if (reveal)
            {
                var r = Cell(i);
                int above = Content.Top - r.Top, below = r.Bottom - Content.Bottom;
                if (above > 0) scroll += list ? above : -above;
                else if (below > 0) scroll += list ? -below : below;
                scroll = Math.Max(0, Math.Min(MaxScroll, scroll));
            }
            Invalidate();
            if (preview.Visible) preview.ShowFor(items[i]);
        }

        public bool HandleKey(Keys key)
        {
            if (key == Keys.Escape) { if (preview.Visible) preview.Close_(); else Dismiss(); return true; }
            if (key == (Keys.Control | Keys.D1)) { SetMode(true); return true; }
            if (key == (Keys.Control | Keys.D2)) { SetMode(false); return true; }
            if (items.Count == 0 || hover < 0) return false;
            if (key == Keys.Space) { if (preview.Visible) preview.Close_(); else preview.ShowFor(items[hover]); return true; }
            if (key == Keys.Enter) { Open(items[hover].Path); return true; }
            int step = 0;
            if (list) step = key == Keys.Up ? 1 : key == Keys.Down ? -1 : 0;
            else step = key == Keys.Left ? -1 : key == Keys.Right ? 1 : key == Keys.Up ? -Columns : key == Keys.Down ? Columns : 0;
            if (step == 0) return false;
            Select(Math.Max(0, Math.Min(items.Count - 1, hover + step)), true);
            return true;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            return HandleKey(keyData) || base.ProcessCmdKey(ref msg, keyData);
        }

        void Open(string path)
        {
            Dismiss();
            Run(path, null);
        }

        static void Run(string file, string args)
        {
            try { System.Diagnostics.Process.Start(file, args ?? ""); }
            catch (System.ComponentModel.Win32Exception ex) { MessageBox.Show(ex.Message, "Pile"); }
            catch (FileNotFoundException ex) { MessageBox.Show(ex.Message, "Pile"); }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Dismiss(); }
            base.OnFormClosing(e);
        }

        // Rendu opaque dans une image, pour vérifier la mise en page sans piloter la souris.
        public void Shot(string output, string mode)
        {
            IntPtr force = Handle;
            loader.Synchronous = true;
            Theme = Theme.Current(ForceLight);
            anchor = Cursor.Position;
            list = mode != "grille";
            Reload();
            Place();
            using (var bmp = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(bmp)) Render(g, false);
                bmp.Save(output, ImageFormat.Png);
            }
        }
    }
}
