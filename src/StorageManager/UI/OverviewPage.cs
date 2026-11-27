using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using StorageManager.Core;

namespace StorageManager.UI
{
    /// <summary>Base for pages built as a vertical stack of full-width blocks.</summary>
    public class StackPage : Page
    {
        protected readonly FlowLayoutPanel Body;

        public StackPage()
        {
            Body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Bg };
            Controls.Add(Body);
            Body.Resize += (s, e) => FitWidths();
        }

        protected int InnerWidth => Math.Max(Dpi.S(300), Body.ClientSize.Width - Dpi.S(24));

        protected void FitWidths()
        {
            Body.SuspendLayout();
            foreach (Control c in Body.Controls) if (c.Tag as string != "auto") c.Width = InnerWidth;
            Body.ResumeLayout();
        }

        protected void Clear()
        {
            foreach (Control c in Body.Controls.Cast<Control>().ToList()) c.Dispose();
            Body.Controls.Clear();
        }

        protected T Add<T>(T c) where T : Control
        {
            if (c.Tag as string != "auto") c.Width = InnerWidth;
            Body.Controls.Add(c);
            return c;
        }

        protected Card NewCard(int height)
        {
            return new Card { Height = Dpi.S(height), Margin = new Padding(0, 0, 0, Dpi.S(12)) };
        }

        protected static System.Windows.Forms.Label Place(Control parent, string text, Font font, Color color, int x, int y, int w = 0)
        {
            var l = new System.Windows.Forms.Label { Text = text, Font = font, ForeColor = color, Location = new Point(x, y), BackColor = Color.Transparent };
            if (w > 0) { l.AutoSize = false; l.Width = w; l.Height = TextRenderer.MeasureText(text, font, new Size(w, Dpi.S(1000)), TextFormatFlags.WordBreak).Height + Dpi.S(2); }
            else l.AutoSize = true;
            parent.Controls.Add(l);
            return l;
        }
    }

    public class OverviewPage : StackPage
    {
        List<GrowthItem> growth;

        public override void OnShow(object arg) { Render(); }
        public override void OnScanChanged() { Render(); }

        void Render()
        {
            Body.SuspendLayout();
            Clear();
            Add(new System.Windows.Forms.Label { Text = "Overview", Font = Theme.H1, AutoSize = false, Height = Dpi.S(40), ForeColor = Theme.Text });

            // drive cards
            var drivesRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = new Padding(0, 0, 0, Dpi.S(8)), Tag = "auto", MaximumSize = new Size(InnerWidth, 0) };
            foreach (var d in Main.DriveList)
            {
                var c = new Card { Width = Dpi.S(250), Height = Dpi.S(108), Margin = new Padding(0, 0, Dpi.S(12), Dpi.S(12)), Cursor = Cursors.Hand };
                bool selected = Main.CurrentKey != null && Path.GetPathRoot(Main.CurrentKey).Equals(d.Root, StringComparison.OrdinalIgnoreCase);
                if (selected) c.BackColor = Theme.AccentLight;
                var nameLbl = Place(c, d.Display, Theme.Bold, Theme.Text, Dpi.S(14), Dpi.S(10));
                nameLbl.AutoSize = false; nameLbl.Width = Dpi.S(222); nameLbl.Height = Dpi.S(20); nameLbl.AutoEllipsis = true;
                Place(c, (d.Media.Length > 0 ? d.Media : "Drive") + (d.External ? " · external" : " · internal"), Theme.Small, Theme.Muted, Dpi.S(14), Dpi.S(32));
                var bar = new SegmentBar { Location = new Point(Dpi.S(14), Dpi.S(56)), Width = Dpi.S(220), Height = Dpi.S(10), Total = d.Total };
                bool low = d.FreePercent < 10;
                bar.Segments = new[] { (d.Total - d.Free, low ? Theme.ReviewFg : Theme.Accent) };
                c.Controls.Add(bar);
                Place(c, Util.Size(d.Free) + " free of " + Util.Size(d.Total) + " (" + d.FreePercent.ToString("0") + "%)", Theme.Small, low ? Theme.ReviewFg : Theme.Muted, Dpi.S(14), Dpi.S(74));
                var root = d.Root;
                EventHandler click = (s, e) => Main.SelectDrive(root);
                c.Click += click;
                foreach (Control ch in c.Controls) ch.Click += click;
                drivesRow.Controls.Add(c);
            }
            Add(drivesRow);

            var scan = Main.CurrentScan;
            if (Main.Scanning && scan == null)
            {
                var c = Add(NewCard(70));
                Place(c, "Scanning... results appear here when it's done.", Theme.Font, Theme.Muted, Dpi.S(14), Dpi.S(24));
            }
            else if (scan == null)
            {
                var c = Add(NewCard(110));
                Place(c, "Scan " + (Main.CurrentKey ?? "a drive") + " to see where your space goes", Theme.H2, Theme.Text, Dpi.S(14), Dpi.S(12));
                Place(c, "The scan reads every folder, including other users' and hidden ones. It usually takes under a minute.", Theme.Font, Theme.Muted, Dpi.S(14), Dpi.S(40));
                var b = Theme.Button("Scan now", true);
                b.Location = new Point(Dpi.S(14), Dpi.S(68));
                b.Click += (s, e) => { if (Main.CurrentKey != null) Main.StartScan(Main.CurrentKey); };
                c.Controls.Add(b);
            }
            else
            {
                RenderScan(scan);
            }
            Body.ResumeLayout();
            FitWidths();
        }

        void RenderScan(ScanResult scan)
        {
            // breakdown
            var card = Add(NewCard(146));
            var isDrive = scan.Root.Name.Length <= 3;
            Place(card, isDrive ? "What's using " + scan.Root.Name.TrimEnd('\\') : scan.Root.Name, Theme.H2, Theme.Text, Dpi.S(14), Dpi.S(10));
            Place(card, isDrive ? Util.Size(scan.UsedOnDrive) + " used · " + Util.Size(scan.DriveFree) + " free · scanned " + Util.Ago(scan.When) : Util.Size(scan.Root.Size) + " · " + scan.Root.Files.ToString("N0") + " files", Theme.Small, Theme.Muted, Dpi.S(14), Dpi.S(36));
            var bar = new SegmentBar { Location = new Point(Dpi.S(14), Dpi.S(60)), Width = InnerWidth - Dpi.S(30), Height = Dpi.S(16), Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
            var top = scan.Root.Children.Take(6).ToList();
            long other = scan.Root.Size - top.Sum(n => n.Size);
            var segs = new List<(long, Color)>();
            for (int i = 0; i < top.Count; i++) segs.Add((top[i].Size, Theme.Blues[i]));
            segs.Add((other, Theme.Blues[6]));
            if (isDrive) segs.Add((scan.Unaccounted, Color.FromArgb(200, 205, 212)));
            bar.Segments = segs.ToArray();
            bar.Total = isDrive ? scan.UsedOnDrive : scan.Root.Size;
            card.Controls.Add(bar);
            var legend = new FlowLayoutPanel { Location = new Point(Dpi.S(14), Dpi.S(86)), Width = InnerWidth - Dpi.S(30), Height = Dpi.S(52), WrapContents = true, BackColor = Color.Transparent, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
            for (int i = 0; i < top.Count; i++) legend.Controls.Add(Legend(top[i].Name + " " + Util.Size(top[i].Size), Theme.Blues[i]));
            legend.Controls.Add(Legend("Other " + Util.Size(other), Theme.Blues[6]));
            if (isDrive && scan.Unaccounted > 0) legend.Controls.Add(Legend("Not visible to scan " + Util.Size(scan.Unaccounted), Color.FromArgb(200, 205, 212)));
            card.Controls.Add(legend);

            // two columns
            var grid = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Height = Dpi.S(330), Margin = new Padding(0, 0, 0, Dpi.S(12)), BackColor = Theme.Bg };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            Add(grid);

            var left = new Card { Dock = DockStyle.Fill, Margin = new Padding(0, 0, Dpi.S(6), 0), Padding = new Padding(Dpi.S(14), Dpi.S(40), Dpi.S(14), Dpi.S(8)) };
            grid.Controls.Add(left, 0, 0);
            Place(left, "Biggest folders", Theme.H2, Theme.Text, Dpi.S(14), Dpi.S(10));
            var list = Theme.List(("Name", 200), ("Size", 90), ("Share", 120));
            list.OwnerDraw = true;
            list.DrawColumnHeader += (s, e) => e.DrawDefault = true;
            list.DrawSubItem += (s, e) =>
            {
                if (e.ColumnIndex == 2)
                {
                    e.DrawBackground();
                    var n = (Node)e.Item.Tag;
                    var w = (int)((e.Bounds.Width - 12) * (scan.Root.Size > 0 ? (double)n.Size / scan.Root.Size : 0));
                    using (var b = new SolidBrush(Color.FromArgb(234, 237, 241))) e.Graphics.FillRectangle(b, e.Bounds.X + Dpi.S(4), e.Bounds.Y + e.Bounds.Height / 2 - Dpi.S(3), e.Bounds.Width - Dpi.S(12), Dpi.S(6));
                    using (var b = new SolidBrush(Theme.Accent)) e.Graphics.FillRectangle(b, e.Bounds.X + Dpi.S(4), e.Bounds.Y + e.Bounds.Height / 2 - Dpi.S(3), Math.Max(1, w), Dpi.S(6));
                }
                else e.DrawDefault = true;
            };
            foreach (var n in scan.Root.Children.Take(14))
            {
                var it = new ListViewItem(new[] { n.Name, Util.Size(n.Size), "" }) { Tag = n };
                list.Items.Add(it);
            }
            list.DoubleClick += (s, e) => { if (list.SelectedItems.Count > 0) Main.Navigate("explore", ((Node)list.SelectedItems[0].Tag).FullPath); };
            left.Controls.Add(list);
            left.Controls.Add(new System.Windows.Forms.Label { Text = "Double-click a folder to open it in Explore.", Font = Theme.Small, ForeColor = Theme.Muted, Dock = DockStyle.Bottom, Height = Dpi.S(22), TextAlign = ContentAlignment.BottomLeft });

            var right = new Card { Dock = DockStyle.Fill, Margin = new Padding(Dpi.S(6), 0, 0, 0), Padding = new Padding(Dpi.S(14), Dpi.S(40), Dpi.S(14), Dpi.S(8)) };
            grid.Controls.Add(right, 1, 0);
            Place(right, "Hidden space users", Theme.H2, Theme.Text, Dpi.S(14), Dpi.S(10));
            var hogs = Theme.List(("Item", 220), ("Size", 90));
            right.Controls.Add(hogs);
            right.Controls.Add(new System.Windows.Forms.Label { Text = "These don't show when you browse normally. Double-click one for details.", Font = Theme.Small, ForeColor = Theme.Muted, Dock = DockStyle.Bottom, Height = Dpi.S(22), TextAlign = ContentAlignment.BottomLeft });
            FillHogs(scan, hogs);

            // what grew
            if (isDrive) RenderGrowth(scan);

            var actions = Add(NewCard(64));
            var row = Theme.Row(); row.Location = new Point(Dpi.S(14), Dpi.S(14));
            var b1 = Theme.Button("Find what can be freed", true); b1.Click += (s, e) => Main.Navigate("cleanup");
            var b2 = Theme.Button("Large files"); b2.Click += (s, e) => Main.Navigate("large");
            var b3 = Theme.Button("Duplicates"); b3.Click += (s, e) => Main.Navigate("dupes");
            var b4 = Theme.Button("Explore everything"); b4.Click += (s, e) => Main.Navigate("explore");
            row.Controls.AddRange(new Control[] { b1, b2, b3, b4 });
            actions.Controls.Add(row);
        }

        Control Legend(string text, Color c)
        {
            var p = new Panel { Height = Dpi.S(20), Width = TextRenderer.MeasureText(text, Theme.Small).Width + Dpi.S(26), Margin = new Padding(0, 0, Dpi.S(12), Dpi.S(4)), BackColor = Color.Transparent };
            p.Paint += (s, e) =>
            {
                using (var b = new SolidBrush(c)) e.Graphics.FillRectangle(b, 0, Dpi.S(5), Dpi.S(10), Dpi.S(10));
                TextRenderer.DrawText(e.Graphics, text, Theme.Small, new Point(Dpi.S(14), Dpi.S(2)), Theme.Muted);
            };
            return p;
        }

        void FillHogs(ScanResult scan, ListView hogs)
        {
            var root = scan.Root;
            void AddRow(string name, long size, string path = null)
            {
                if (size <= 0) return;
                hogs.Items.Add(new ListViewItem(new[] { name, Util.Size(size) }) { Tag = path });
            }
            Node f;
            if ((f = root.Find(root.Name + "hiberfil.sys")) != null) AddRow("Hibernation file", f.Size);
            if ((f = root.Find(root.Name + "pagefile.sys")) != null) AddRow("Page file (virtual memory)", f.Size);
            if ((f = root.Find(root.Name + "swapfile.sys")) != null) AddRow("Swap file", f.Size);
            if ((f = root.Find(root.Name + "Windows.old")) != null) AddRow("Previous Windows version", f.Size, f.FullPath);
            if ((f = root.Find(root.Name + @"Windows\WinSxS")) != null) AddRow("Windows component store (looks bigger than it is)", f.Size, f.FullPath);
            if ((f = root.Find(root.Name + @"Windows\Installer")) != null) AddRow("Windows Installer cache (needed for updates)", f.Size);
            foreach (var u in Util.UserProfileDirs())
            {
                var n = Path.GetFileName(u);
                if ((f = root.Find(Path.Combine(u, @"AppData\Roaming\Apple Computer\MobileSync\Backup"))) != null) AddRow("iPhone backups (" + n + ")", f.Size, f.FullPath);
                if ((f = root.Find(Path.Combine(u, @"Documents\Samsung\SmartSwitch"))) != null) AddRow("Samsung phone backups (" + n + ")", f.Size, f.FullPath);
                if ((f = root.Find(Path.Combine(u, @"AppData\Local\Temp"))) != null) AddRow("Temporary files (" + n + ")", f.Size, f.FullPath);
            }
            // virtual disks from WSL, Docker, Hyper-V
            var vhds = Scanner.AllFiles(root).Where(x => x.Size > 1L << 30 && (x.Name.EndsWith(".vhdx", StringComparison.OrdinalIgnoreCase) || x.Name.EndsWith(".vhd", StringComparison.OrdinalIgnoreCase))).Take(5);
            foreach (var v in vhds) AddRow("Virtual disk: " + v.Name + " (WSL/Docker)", v.Size, v.FullPath);
            if (root.Name.Length <= 3)
            {
                long rp = Cleanup.RestorePointsSize();
                AddRow("System Restore points", rp);
                long unaccounted = Math.Max(0, scan.Unaccounted - rp);
                AddRow("Not visible to scan (system data, blocked folders)", unaccounted);
            }
            hogs.DoubleClick += (s, e) =>
            {
                if (hogs.SelectedItems.Count == 0) return;
                var p = hogs.SelectedItems[0].Tag as string;
                if (p != null) Main.Navigate("explore", p); else Main.Navigate("cleanup");
            };
        }

        void RenderGrowth(ScanResult scan)
        {
            var card = Add(NewCard(64));
            Place(card, "What grew since the last scan", Theme.H2, Theme.Text, Dpi.S(14), Dpi.S(10));
            var files = ScanHistory.Files(scan.Drive);
            if (files.Count < 2)
            {
                Place(card, "Scan again another day to see what changed. Each scan is compared with the one before.", Theme.Font, Theme.Muted, Dpi.S(14), Dpi.S(36));
                return;
            }
            var older = ScanHistory.Load(files[files.Count - 2]);
            var newer = ScanHistory.Load(files[files.Count - 1]);
            try { growth = ScanHistory.Compare(older, newer); } catch { growth = new List<GrowthItem>(); }
            long delta = newer.Total - older.Total;
            double span = (newer.When - older.When).TotalDays;
            Place(card, "Since " + older.When.ToString("d MMM, HH:mm") + ": " + (delta >= 0 ? "+" : "−") + Util.Size(Math.Abs(delta)) + " in total", Theme.Font, Theme.Muted, Dpi.S(14), Dpi.S(36));
            int y = Dpi.S(62);
            if (delta > 5L * 1024 * 1024 * 1024 && span < 7)
            {
                var warn = Place(card, "Unusual jump: more than 5 GB in under a week. If you didn't add big files, check the folders below. A runaway log file or unwanted software can cause this.", Theme.Font, Theme.ReviewFg, Dpi.S(14), y, InnerWidth - Dpi.S(40));
                y += warn.Height + Dpi.S(6);
            }
            foreach (var g in growth.Take(6))
            {
                var sign = g.Delta >= 0 ? "+" : "−";
                var l = Place(card, sign + Util.Size(Math.Abs(g.Delta)) + "   " + g.Path, Theme.Font, g.Delta >= 0 ? Theme.Text : Theme.Muted, Dpi.S(14), y);
                var path = g.Path;
                l.Cursor = Cursors.Hand;
                l.Click += (s, e) => Main.Navigate("explore", path);
                y += Dpi.S(24);
            }
            if (growth.Count == 0) { Place(card, "No folder changed by more than 50 MB.", Theme.Font, Theme.Muted, Dpi.S(14), y); y += Dpi.S(24); }
            card.Height = y + Dpi.S(12);
        }
    }
}
