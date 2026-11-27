using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace StorageManager.UI
{
    /// <summary>Tiny folder and file icons drawn in code (keeps the app small).</summary>
    public static class Icons
    {
        static ImageList list;
        static int listDpi;
        public static ImageList List
        {
            get
            {
                if (list != null && listDpi == Dpi.Value) return list;
                listDpi = Dpi.Value;
                list = new ImageList { ImageSize = new Size(Dpi.S(16), Dpi.S(16)), ColorDepth = ColorDepth.Depth32Bit };
                var folder = new Bitmap(Dpi.S(16), Dpi.S(16));
                using (var g = Graphics.FromImage(folder))
                {
                    g.ScaleTransform(Dpi.F, Dpi.F);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var b = new SolidBrush(Color.FromArgb(240, 190, 70))) { g.FillRectangle(b, 1, 3, 6, 3); g.FillRectangle(b, 1, 5, 14, 9); }
                    using (var b = new SolidBrush(Color.FromArgb(250, 210, 100))) g.FillRectangle(b, 1, 6, 14, 8);
                }
                var file = new Bitmap(Dpi.S(16), Dpi.S(16));
                using (var g = Graphics.FromImage(file))
                {
                    g.ScaleTransform(Dpi.F, Dpi.F);
                    using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, 3, 1, 10, 14);
                    using (var p = new Pen(Color.FromArgb(150, 160, 170))) g.DrawRectangle(p, 3, 1, 10, 14);
                    using (var p = new Pen(Color.FromArgb(190, 200, 210))) { g.DrawLine(p, 5, 5, 11, 5); g.DrawLine(p, 5, 8, 11, 8); g.DrawLine(p, 5, 11, 9, 11); }
                }
                list.Images.Add(folder);
                list.Images.Add(file);
                return list;
            }
        }
    }
}
