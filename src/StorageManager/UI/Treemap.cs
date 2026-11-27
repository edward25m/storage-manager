using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using StorageManager.Core;

namespace StorageManager.UI
{
    /// <summary>Squarified treemap: each block's area is proportional to its size. Shows two levels.</summary>
    public class Treemap : Control
    {
        Node root;
        readonly List<(RectangleF rect, Node node, int depth)> blocks = new List<(RectangleF, Node, int)>();
        Node hover;
        readonly ToolTip tip = new ToolTip();
        public event Action<Node> NodeClicked;
        public event Action<Node> NodeDoubleClicked;

        public Treemap()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
        }

        public Node Root { get { return root; } set { root = value; Relayout(); Invalidate(); } }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }

        void Relayout()
        {
            blocks.Clear();
            if (root?.Children == null || Width < 10 || Height < 10) return;
            var items = root.Children.Where(c => c.Size > 0).ToList();
            var rect = new RectangleF(0, 0, Width - 1, Height - 1);
            foreach (var (r, n) in Squarify(items, rect))
            {
                blocks.Add((r, n, 0));
                if (n.Children != null && r.Width > Dpi.S(60) && r.Height > Dpi.S(40))
                {
                    var inner = new RectangleF(r.X + Dpi.S(3), r.Y + Dpi.S(20), r.Width - Dpi.S(6), r.Height - Dpi.S(23));
                    if (inner.Width > 10 && inner.Height > 10)
                        foreach (var (r2, n2) in Squarify(n.Children.Where(c => c.Size > 0).Take(60).ToList(), inner))
                            blocks.Add((r2, n2, 1));
                }
            }
        }

        static List<(RectangleF, Node)> Squarify(List<Node> nodes, RectangleF rect)
        {
            var result = new List<(RectangleF, Node)>();
            double total = nodes.Sum(n => (double)n.Size);
            if (total <= 0) return result;
            var scaled = nodes.Select(n => (node: n, area: n.Size / total * rect.Width * rect.Height)).Where(x => x.area >= 2).ToList();
            var row = new List<(Node node, double area)>();
            var r = rect;
            int i = 0;
            while (i < scaled.Count)
            {
                double side = Math.Min(r.Width, r.Height);
                var candidate = new List<(Node, double)>(row) { scaled[i] };
                if (row.Count == 0 || Worst(candidate, side) <= Worst(row, side)) { row.Add(scaled[i]); i++; }
                else { r = LayoutRow(row, r, result); row.Clear(); }
            }
            if (row.Count > 0) LayoutRow(row, r, result);
            return result;
        }

        static double Worst(List<(Node node, double area)> row, double side)
        {
            double sum = row.Sum(x => x.area), max = row.Max(x => x.area), min = row.Min(x => x.area);
            double s2 = side * side, sum2 = sum * sum;
            return Math.Max(s2 * max / sum2, sum2 / (s2 * min));
        }

        static RectangleF LayoutRow(List<(Node node, double area)> row, RectangleF r, List<(RectangleF, Node)> result)
        {
            double sum = row.Sum(x => x.area);
            if (r.Width >= r.Height)
            {
                float w = (float)(sum / r.Height);
                float y = r.Y;
                foreach (var x in row) { float h = (float)(x.area / w); result.Add((new RectangleF(r.X, y, w, h), x.node)); y += h; }
                return new RectangleF(r.X + w, r.Y, r.Width - w, r.Height);
            }
            else
            {
                float h = (float)(sum / r.Width);
                float x0 = r.X;
                foreach (var x in row) { float w = (float)(x.area / h); result.Add((new RectangleF(x0, r.Y, w, h), x.node)); x0 += w; }
                return new RectangleF(r.X, r.Y + h, r.Width, r.Height - h);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.White);
            if (blocks.Count == 0)
            {
                TextRenderer.DrawText(g, root == null ? "Scan a drive to see the map." : "Nothing to show here.", Theme.Font, ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            int top = 0;
            foreach (var b in blocks)
            {
                var r = Rectangle.Round(b.rect);
                if (r.Width < 1 || r.Height < 1) continue;
                Color fill;
                if (b.depth == 0) { fill = b.node.IsDir ? Theme.Blues[Math.Min(5, 3 + (top++ % 3))] : Color.FromArgb(205, 225, 247); }
                else fill = b.node.IsDir ? Color.FromArgb(205, 225, 247) : Color.FromArgb(230, 241, 251);
                if (b.node == hover) fill = ControlPaint.Light(fill, 0.3f);
                using (var br = new SolidBrush(fill)) g.FillRectangle(br, r);
                using (var pen = new Pen(Color.White, b.depth == 0 ? Dpi.S(2f) : Dpi.S(1f))) g.DrawRectangle(pen, r);
                if (b.depth == 0 && r.Width > Dpi.S(50) && r.Height > Dpi.S(18))
                {
                    var fg = fill.GetBrightness() < 0.55 ? Color.White : Theme.Text;
                    TextRenderer.DrawText(g, b.node.Name + "  " + Util.Size(b.node.Size), Theme.Small, new Rectangle(r.X + Dpi.S(4), r.Y + Dpi.S(2), r.Width - Dpi.S(8), Dpi.S(16)), fg, TextFormatFlags.EndEllipsis | TextFormatFlags.Left);
                }
                else if (b.depth == 1 && r.Width > Dpi.S(70) && r.Height > Dpi.S(16))
                {
                    TextRenderer.DrawText(g, b.node.Name, Theme.Small, new Rectangle(r.X + Dpi.S(3), r.Y + Dpi.S(1), r.Width - Dpi.S(6), Dpi.S(15)), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.Left);
                }
            }
        }

        Node HitTest(Point p)
        {
            Node found = null;
            foreach (var b in blocks) if (b.rect.Contains(p)) found = b.node; // deepest wins (added later)
            return found;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var n = HitTest(e.Location);
            if (n != hover)
            {
                hover = n;
                Invalidate();
                tip.SetToolTip(this, n == null ? "" : n.Name + "\n" + Util.Size(n.Size) + (n.IsDir ? " · " + n.Files.ToString("N0") + " files" : ""));
            }
        }

        protected override void OnMouseLeave(EventArgs e) { hover = null; Invalidate(); }

        protected override void OnMouseClick(MouseEventArgs e) { var n = HitTest(e.Location); if (n != null) NodeClicked?.Invoke(n); }

        protected override void OnMouseDoubleClick(MouseEventArgs e) { var n = HitTest(e.Location); if (n != null) NodeDoubleClicked?.Invoke(n); }
    }
}
