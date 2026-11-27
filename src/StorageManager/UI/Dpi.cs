using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StorageManager.UI
{
    /// <summary>Screen scaling. All layout numbers are written for 100% scaling and multiplied here, so text and boxes grow together and stay sharp.</summary>
    public static class Dpi
    {
        public static int Value { get; private set; } = 96;
        public static float F { get; private set; } = 1f;

        [DllImport("user32.dll")] static extern uint GetDpiForSystem();

        public static void InitFromSystem()
        {
            int dpi = 96;
            try { dpi = (int)GetDpiForSystem(); }
            catch { try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = (int)g.DpiX; } catch { } }
            Init(dpi);
        }

        public static void Init(int dpi)
        {
            if (dpi < 96) dpi = 96;
            Value = dpi;
            F = dpi / 96f;
        }

        public static int S(int px) => (int)Math.Round(px * F);
        public static float S(float px) => px * F;
        public static Point P(int x, int y) => new Point(S(x), S(y));
        public static Size Sz(int w, int h) => new Size(S(w), S(h));
    }
}
