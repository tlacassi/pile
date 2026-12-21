// Apparence Windows 11 : suit le thème, la couleur d'accentuation, la transparence,
// les animations et le contraste élevé. Le registre est seulement lu.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Pile
{
    class Theme
    {
        public bool Dark, Transparency, Animations, HighContrast;
        public Color Accent, Back, Footer, Text, SubText, Hover, Selected, Stroke, MenuBack;

        public static readonly string TextFamily = Family("Segoe UI Variable Text", "Segoe UI");
        public static readonly string TitleFamily = Family("Segoe UI Variable Text Semibold", "Segoe UI Semibold");
        public static readonly string IconFamily = Family("Segoe Fluent Icons", "Segoe MDL2 Assets");

        static string Family(string wanted, string fallback)
        {
            using (var f = new Font(wanted, 9f)) return f.Name == wanted ? wanted : fallback;
        }

        static int Read(string key, string name, int fallback)
        {
            object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\" + key, name, null);
            return v is int ? (int)v : fallback;
        }

        public static Theme Current(bool? forceLight)
        {
            var t = new Theme();
            const string personalize = @"CurrentVersion\Themes\Personalize";
            // La barre des tâches et ses panneaux suivent le thème "système", pas celui des applications.
            t.Dark = forceLight.HasValue ? !forceLight.Value : Read(personalize, "SystemUsesLightTheme", 0) == 0;
            t.HighContrast = SystemInformation.HighContrast;
            t.Transparency = !t.HighContrast && Read(personalize, "EnableTransparency", 1) != 0;
            int animate = 1;
            Native.SystemParametersInfo(0x1042, 0, ref animate, 0);
            t.Animations = animate != 0;
            uint abgr = unchecked((uint)Read("DWM", "AccentColor", unchecked((int)0xFFD47800)));
            t.Accent = Color.FromArgb((int)(abgr & 255), (int)((abgr >> 8) & 255), (int)((abgr >> 16) & 255));

            if (t.HighContrast)
            {
                t.Back = t.Footer = t.MenuBack = SystemColors.Window;
                t.Text = t.SubText = t.Stroke = SystemColors.WindowText;
                t.Hover = t.Selected = SystemColors.Highlight;
                t.Accent = SystemColors.Highlight;
            }
            else if (t.Dark)
            {
                t.Back = Color.FromArgb(44, 44, 44);
                t.MenuBack = Color.FromArgb(44, 44, 44);
                t.Footer = Color.FromArgb(50, 0, 0, 0);
                t.Text = Color.White;
                t.SubText = Color.FromArgb(197, 255, 255, 255);
                t.Hover = Color.FromArgb(22, 255, 255, 255);
                t.Selected = Color.FromArgb(34, 255, 255, 255);
                t.Stroke = Color.FromArgb(28, 255, 255, 255);
            }
            else
            {
                t.Back = Color.FromArgb(243, 243, 243);
                t.MenuBack = Color.FromArgb(249, 249, 249);
                t.Footer = Color.FromArgb(14, 0, 0, 0);
                t.Text = Color.FromArgb(26, 26, 26);
                t.SubText = Color.FromArgb(96, 96, 96);
                t.Hover = Color.FromArgb(14, 0, 0, 0);
                t.Selected = Color.FromArgb(24, 0, 0, 0);
                t.Stroke = Color.FromArgb(24, 0, 0, 0);
            }
            return t;
        }

        // Coins arrondis, bordure sombre ou claire et, si demandé, fond acrylique de Windows 11.
        public void Apply(IntPtr window, bool acrylic)
        {
            int round = 2, dark = Dark ? 1 : 0, backdrop = acrylic && Transparency ? 3 : 1;
            Native.DwmSetWindowAttribute(window, 33, ref round, 4);
            Native.DwmSetWindowAttribute(window, 20, ref dark, 4);
            if (!acrylic) return;
            var margins = new Native.MARGINS { left = -1, right = -1, top = -1, bottom = -1 };
            Native.DwmExtendFrameIntoClientArea(window, ref margins);
            Native.DwmSetWindowAttribute(window, 38, ref backdrop, 4);
        }

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void Fill(Graphics g, Color color, RectangleF r, float radius)
        {
            using (var brush = new SolidBrush(color))
            using (var path = Rounded(r, radius))
                g.FillPath(brush, path);
        }
    }

    // Menu contextuel aux couleurs de Windows 11.
    class MenuRenderer : ToolStripProfessionalRenderer
    {
        readonly Theme theme;
        public MenuRenderer(Theme theme) { this.theme = theme; RoundedEdges = false; }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(theme.MenuBack); }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Fill(e.Graphics, theme.Selected, new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2), 4);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = theme.HighContrast && e.Item.Selected ? SystemColors.HighlightText : theme.Text;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var pen = new Pen(theme.Stroke)) e.Graphics.DrawLine(pen, 0, e.Item.Height / 2, e.Item.Width, e.Item.Height / 2);
        }
    }
}
