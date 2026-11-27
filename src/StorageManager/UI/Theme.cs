using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using StorageManager.Core;

namespace StorageManager.UI
{
    public static class Theme
    {
        public static readonly Color Bg = Color.White;
        public static readonly Color NavBg = Color.FromArgb(245, 247, 250);
        public static readonly Color PanelBg = Color.FromArgb(248, 249, 251);
        public static readonly Color Border = Color.FromArgb(225, 228, 232);
        public static readonly Color Text = Color.FromArgb(32, 33, 36);
        public static readonly Color Muted = Color.FromArgb(95, 99, 104);
        public static readonly Color Accent = Color.FromArgb(24, 95, 165);
        public static readonly Color AccentLight = Color.FromArgb(230, 241, 251);
        public static readonly Color Selected = Color.FromArgb(222, 235, 250);

        public static readonly Color[] Blues =
        {
            Color.FromArgb(4, 44, 83), Color.FromArgb(12, 68, 124), Color.FromArgb(24, 95, 165),
            Color.FromArgb(55, 138, 221), Color.FromArgb(133, 183, 235), Color.FromArgb(181, 212, 244),
            Color.FromArgb(205, 225, 247), Color.FromArgb(215, 220, 228)
        };

        public static readonly Color SafeBg = Color.FromArgb(230, 244, 234), SafeFg = Color.FromArgb(30, 110, 50);
        public static readonly Color ReviewBg = Color.FromArgb(254, 243, 214), ReviewFg = Color.FromArgb(133, 79, 11);
        public static readonly Color SystemBg = Color.FromArgb(238, 239, 241), SystemFg = Color.FromArgb(95, 99, 104);
        public static readonly Color ProtBg = Color.FromArgb(230, 241, 251), ProtFg = Color.FromArgb(12, 68, 124);
        public static readonly Color DangerFg = Color.FromArgb(163, 45, 45), DangerBg = Color.FromArgb(252, 235, 235);

        public static Font Font, Small, Bold, H1, H2, Big, Icon;

        /// <summary>Creates the fonts in screen pixels for the current scaling.</summary>
        public static void Init()
        {
            Font F(string name, float px) => new Font(name, px * Dpi.F, GraphicsUnit.Pixel);
            Font = F("Segoe UI", 13f);
            Small = F("Segoe UI", 11.5f);
            Bold = F("Segoe UI Semibold", 13f);
            H1 = F("Segoe UI Semibold", 20f);
            H2 = F("Segoe UI Semibold", 15.5f);
            Big = F("Segoe UI Semibold", 24f);
            Icon = F("Segoe MDL2 Assets", 14.5f);
        }

        public static void LabelColors(Core.Label l, out Color bg, out Color fg)
        {
            switch (l)
            {
                case Core.Label.Safe: bg = SafeBg; fg = SafeFg; break;
                case Core.Label.Review: bg = ReviewBg; fg = ReviewFg; break;
                case Core.Label.Protected: bg = ProtBg; fg = ProtFg; break;
                default: bg = SystemBg; fg = SystemFg; break;
            }
        }

        public static string LabelText(Core.Label l)
        {
            switch (l)
            {
                case Core.Label.Safe: return "Safe";
                case Core.Label.Review: return "Review";
                case Core.Label.Protected: return "Never touch";
                default: return "System";
            }
        }

        public static System.Windows.Forms.Label Lbl(string text, Font font = null, Color? color = null)
        {
            return new System.Windows.Forms.Label
            {
                Text = text,
                AutoSize = true,
                Font = font ?? Font,
                ForeColor = color ?? Text,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 0, 0, Dpi.S(4)),
            };
        }

        public static Button Button(string text, bool primary = false)
        {
            var b = new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlatStyle = FlatStyle.Flat,
                Font = Font,
                Padding = new Padding(Dpi.S(10), Dpi.S(3), Dpi.S(10), Dpi.S(3)),
                Margin = new Padding(0, 0, Dpi.S(8), 0),
                Cursor = Cursors.Hand,
                BackColor = primary ? Accent : Color.White,
                ForeColor = primary ? Color.White : Text,
                UseVisualStyleBackColor = false,
            };
            b.FlatAppearance.BorderColor = primary ? Accent : Border;
            b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(12, 68, 124) : Color.FromArgb(240, 243, 247);
            return b;
        }

        public static ListView List(params (string name, int width)[] cols)
        {
            var lv = new DoubleBufferedListView
            {
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                BorderStyle = BorderStyle.None,
                Font = Font,
                BackColor = Color.White,
                ForeColor = Text,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                Dock = DockStyle.Fill,
            };
            foreach (var c in cols) lv.Columns.Add(c.name, Dpi.S(c.width), c.name.StartsWith("Size") || c.name.StartsWith("Files") || c.name == "Wasted" ? HorizontalAlignment.Right : HorizontalAlignment.Left);
            return lv;
        }

        public static void SetLabelCell(ListViewItem it, int col, Core.Label l)
        {
            it.UseItemStyleForSubItems = false;
            Color bg, fg;
            LabelColors(l, out bg, out fg);
            while (it.SubItems.Count <= col) it.SubItems.Add("");
            it.SubItems[col].Text = LabelText(l);
            it.SubItems[col].BackColor = bg;
            it.SubItems[col].ForeColor = fg;
        }

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static FlowLayoutPanel Row()
        {
            return new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 0, 0, Dpi.S(8)), BackColor = Color.Transparent };
        }
    }

    public class DoubleBufferedListView : ListView
    {
        public DoubleBufferedListView()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }
    }

    /// <summary>White rounded card with a thin border.</summary>
    public class Card : Panel
    {
        public Card()
        {
            BackColor = Color.White;
            Padding = new Padding(Dpi.S(14), Dpi.S(12), Dpi.S(14), Dpi.S(12));
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var p = Theme.Round(r, 8))
            using (var pen = new Pen(Theme.Border))
                e.Graphics.DrawPath(pen, p);
        }
    }

    /// <summary>Horizontal bar made of coloured segments (drive usage).</summary>
    public class SegmentBar : Control
    {
        public (long value, Color color)[] Segments = new (long, Color)[0];
        public long Total;

        public SegmentBar()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = Dpi.S(14);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Color.White);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.Round(r, Math.Min(4, Height / 2)))
            {
                using (var bg = new SolidBrush(Color.FromArgb(234, 237, 241))) g.FillPath(bg, path);
                g.SetClip(path);
                float x = 0;
                if (Total > 0)
                    foreach (var s in Segments)
                    {
                        if (s.value <= 0) continue;
                        float w = (float)Math.Min(Width, Math.Max(0, (double)s.value / Total * Width));
                        if (x >= Width) break;
                        using (var b = new SolidBrush(s.color)) g.FillRectangle(b, x, 0, w + 0.5f, Height);
                        x += w;
                    }
                g.ResetClip();
            }
        }
    }
}
