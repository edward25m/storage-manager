using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using StorageManager.Core;

namespace StorageManager.UI
{
    public class Page : UserControl
    {
        public MainForm Main;
        public Page()
        {
            BackColor = Theme.Bg;
            Font = Theme.Font;
            ForeColor = Theme.Text;
            Dock = DockStyle.Fill;
            Padding = new Padding(20, 16, 20, 16);
            DoubleBuffered = true;
        }
        public virtual void OnShow(object arg) { }
        public virtual void OnScanChanged() { }
    }

    public class MainForm : Form
    {
        public string StartupCommand = "", StartupArg = "";
        public readonly Dictionary<string, ScanResult> Scans = new Dictionary<string, ScanResult>(StringComparer.OrdinalIgnoreCase);
        public string CurrentKey;     // the drive or folder currently shown
        public bool Scanning => scanCts != null;

        readonly EventWaitHandle signal;
        readonly Panel nav, host, top;
        readonly ComboBox driveBox;
        readonly Button scanBtn, cancelBtn;
        readonly System.Windows.Forms.Label scanLabel;
        readonly ProgressBar scanBar;
        readonly Dictionary<string, Page> pages = new Dictionary<string, Page>();
        readonly Dictionary<string, Button> navButtons = new Dictionary<string, Button>();
        readonly System.Windows.Forms.Timer progressTimer = new System.Windows.Forms.Timer { Interval = 250 };
        CancellationTokenSource scanCts;
        ScanProgress scanProgress;
        Page current;
        List<DriveEntry> drives = new List<DriveEntry>();

        public MainForm(EventWaitHandle signal)
        {
            this.signal = signal;
            Text = "Storage manager";
            Font = Theme.Font;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            AutoScaleMode = AutoScaleMode.Dpi;
            Size = new Size(1180, 760);
            MinimumSize = new Size(940, 600);
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Util.ExePath); } catch { }

            // ----- left navigation -----
            nav = new Panel { Dock = DockStyle.Left, Width = 200, BackColor = Theme.NavBg, Padding = new Padding(10, 14, 10, 10) };
            nav.Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, nav.Width - 1, 0, nav.Width - 1, nav.Height); };
            var title = new System.Windows.Forms.Label { Text = "Storage manager", Font = Theme.H2, ForeColor = Theme.Text, AutoSize = false, Height = 34, Dock = DockStyle.Top, Padding = new Padding(6, 4, 0, 0) };
            var navList = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.NavBg, Padding = new Padding(0, 6, 0, 0) };
            nav.Controls.Add(navList);
            nav.Controls.Add(title);

            AddNav(navList, "overview", "", "Overview", new OverviewPage());
            AddNav(navList, "explore", "", "Explore", new ExplorePage());
            AddNav(navList, "cleanup", "", "Cleanup", new CleanupPage());
            AddNav(navList, "large", "", "Large files", new LargeFilesPage());
            AddNav(navList, "dupes", "", "Duplicates", new DuplicatesPage());
            AddNav(navList, "apps", "", "Apps", new AppsPage());
            AddNav(navList, "debloat", "", "De-bloat Windows", new DebloatPage());
            AddNav(navList, "health", "", "Disk health", new HealthPage());
            AddNav(navList, "history", "", "History", new HistoryPage());
            AddNav(navList, "settings", "", "Settings", new SettingsPage());

            // ----- top bar -----
            top = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Theme.Bg, Padding = new Padding(20, 12, 20, 8) };
            top.Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 0, top.Height - 1, top.Width, top.Height - 1); };
            var topRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Bg };
            driveBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, Font = Theme.Font, Margin = new Padding(0, 2, 10, 0) };
            driveBox.SelectedIndexChanged += (s, e) =>
            {
                if (driveBox.SelectedIndex >= 0 && driveBox.SelectedIndex < drives.Count)
                {
                    CurrentKey = drives[driveBox.SelectedIndex].Root;
                    current?.OnScanChanged();
                }
            };
            scanBtn = Theme.Button("Scan", true);
            scanBtn.Click += (s, e) => { if (CurrentKey != null) StartScan(CurrentKey); };
            cancelBtn = Theme.Button("Cancel");
            cancelBtn.Visible = false;
            cancelBtn.Click += (s, e) => scanCts?.Cancel();
            scanBar = new ProgressBar { Style = ProgressBarStyle.Marquee, Width = 120, Height = 8, Visible = false, Margin = new Padding(6, 12, 10, 0) };
            scanLabel = new System.Windows.Forms.Label { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(4, 7, 0, 0), Font = Theme.Font };
            topRow.Controls.AddRange(new Control[] { driveBox, scanBtn, cancelBtn, scanBar, scanLabel });
            top.Controls.Add(topRow);

            host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            Controls.Add(host);
            Controls.Add(top);
            Controls.Add(nav);

            progressTimer.Tick += (s, e) => UpdateProgress();
            Load += OnLoad;
            FormClosing += (s, e) => scanCts?.Cancel();
        }

        void AddNav(FlowLayoutPanel list, string key, string glyph, string text, Page page)
        {
            page.Main = this;
            pages[key] = page;
            var b = new Button
            {
                Text = "   " + text,
                Width = 178, Height = 36,
                FlatStyle = FlatStyle.Flat,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = Theme.Font,
                ForeColor = Theme.Text,
                BackColor = Theme.NavBg,
                Margin = new Padding(0, 0, 0, 2),
                Cursor = Cursors.Hand,
                Tag = glyph,
                Padding = new Padding(26, 0, 0, 0),
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(232, 237, 243);
            b.Paint += (s, e) =>
            {
                TextRenderer.DrawText(e.Graphics, (string)b.Tag, Theme.Icon, new Rectangle(10, 0, 24, b.Height), b.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            };
            b.Click += (s, e) => Navigate(key);
            navButtons[key] = b;
            list.Controls.Add(b);
        }

        public void Navigate(string key, object arg = null)
        {
            Page p;
            if (!pages.TryGetValue(key, out p)) return;
            foreach (var kv in navButtons)
            {
                bool sel = kv.Key == key;
                kv.Value.BackColor = sel ? Theme.Selected : Theme.NavBg;
                kv.Value.ForeColor = sel ? Theme.Accent : Theme.Text;
                kv.Value.Font = sel ? Theme.Bold : Theme.Font;
            }
            if (current != p)
            {
                host.SuspendLayout();
                host.Controls.Clear();
                host.Controls.Add(p);
                host.ResumeLayout();
                current = p;
            }
            p.OnShow(arg);
        }

        void OnLoad(object sender, EventArgs e)
        {
            RefreshDrives();
            Navigate("overview");
            HandleCommand(StartupCommand, StartupArg);
            // listen for requests from the right-click menu while we're open
            var t = new Thread(() =>
            {
                while (!IsDisposed)
                {
                    try
                    {
                        signal.WaitOne();
                        if (IsDisposed) break;
                        string text = File.Exists(Program.PendingFile) ? File.ReadAllText(Program.PendingFile) : "--show\t";
                        try { File.Delete(Program.PendingFile); } catch { }
                        var parts = text.Split('\t');
                        BeginInvoke(new Action(() =>
                        {
                            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                            Activate(); BringToFront();
                            HandleCommand(parts[0], parts.Length > 1 ? parts[1] : "");
                        }));
                    }
                    catch { break; }
                }
            }) { IsBackground = true };
            t.Start();
            Shown += (s2, e2) => BeginInvoke(new Action(FirstRun));
        }

        void FirstRun()
        {
            if (Integration.IsInstalled || Settings.GetBool("askedInstall", false)) return;
            Settings.SetBool("askedInstall", true);
            var r = MessageBox.Show(this,
                "Install Storage manager on this PC?\n\nThis adds it to the Start menu, adds \"Storage manager\" to the right-click menu on folders and drives, and turns on low-space warnings.\n\nYou can remove it any time from Settings > Apps.",
                "Storage manager", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r == DialogResult.Yes)
            {
                Cursor = Cursors.WaitCursor;
                try { Integration.Install(); MessageBox.Show(this, "Installed. You'll find Storage manager in the Start menu.\n\nOn Windows 11, the right-click entries are under \"Show more options\".", "Storage manager"); }
                catch (Exception ex) { MessageBox.Show(this, "Couldn't install: " + ex.Message, "Storage manager"); }
                Cursor = Cursors.Default;
            }
        }

        public static string NormalizePath(string arg)
        {
            arg = (arg ?? "").Trim().Trim('"');
            if (arg.Length == 2 && arg[1] == ':') arg += "\\";
            return arg;
        }

        public void HandleCommand(string cmd, string arg)
        {
            arg = NormalizePath(arg);
            switch (cmd)
            {
                case "--analyze":
                    if (arg.Length > 0) { SelectKey(arg); StartScan(arg); Navigate(arg.Length <= 3 ? "overview" : "explore"); }
                    break;
                case "--large":
                    if (arg.Length > 0) { SelectKey(arg); Navigate("large", arg); if (!Scans.ContainsKey(arg)) StartScan(arg); }
                    break;
                case "--dupes":
                    if (arg.Length > 0) { Navigate("dupes", arg); }
                    break;
                case "--clean":
                    if (arg.Length > 0) { SelectKey(arg); StartScan(arg); Navigate("explore", arg); }
                    break;
                case "--cleandrive":
                    Navigate("cleanup");
                    break;
                case "--health":
                    Navigate("health", arg);
                    break;
            }
        }

        public void RefreshDrives()
        {
            Drives.Refresh();
            drives = Drives.List();
            var keep = CurrentKey;
            driveBox.Items.Clear();
            foreach (var d in drives)
                driveBox.Items.Add(d.Display + "  ·  " + Util.Size(d.Free) + " free" + (d.Media.Length > 0 ? "  ·  " + d.Media : "") + (d.External ? "  ·  external" : ""));
            int idx = keep == null ? drives.FindIndex(d => d.Root.Equals(Util.SystemDrive, StringComparison.OrdinalIgnoreCase)) : drives.FindIndex(d => d.Root.Equals(keep, StringComparison.OrdinalIgnoreCase));
            if (idx < 0 && drives.Count > 0) idx = 0;
            if (idx >= 0) driveBox.SelectedIndex = idx;
            if (keep != null && keep.Length > 3) CurrentKey = keep;
        }

        public List<DriveEntry> DriveList => drives;

        void SelectKey(string key)
        {
            var root = Path.GetPathRoot(key);
            int idx = drives.FindIndex(d => d.Root.Equals(root, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0 && driveBox.SelectedIndex != idx) driveBox.SelectedIndex = idx;
            CurrentKey = key;
        }

        public void SelectDrive(string root)
        {
            SelectKey(root);
            current?.OnScanChanged();
        }

        public ScanResult CurrentScan
        {
            get
            {
                if (CurrentKey == null) return null;
                ScanResult r;
                return Scans.TryGetValue(CurrentKey, out r) ? r : null;
            }
        }

        /// <summary>The most complete scan covering a path (its drive scan, or a folder scan).</summary>
        public ScanResult ScanFor(string path)
        {
            ScanResult best = null;
            foreach (var s in Scans.Values)
                if (Util.IsUnder(path, s.Root.Name) && (best == null || s.Root.Name.Length < best.Root.Name.Length)) best = s;
            return best;
        }

        public void StartScan(string path)
        {
            if (scanCts != null) { MessageBox.Show(this, "A scan is already running.", "Storage manager"); return; }
            scanCts = new CancellationTokenSource();
            scanProgress = new ScanProgress();
            var ct = scanCts.Token;
            var prog = scanProgress;
            scanBtn.Visible = false;
            cancelBtn.Visible = true;
            scanBar.Visible = true;
            progressTimer.Start();
            current?.OnScanChanged();
            Task.Run(() => Scanner.Scan(path, prog, ct), ct).ContinueWith(t =>
            {
                BeginInvoke(new Action(() =>
                {
                    progressTimer.Stop();
                    scanCts = null;
                    scanBtn.Visible = true;
                    cancelBtn.Visible = false;
                    scanBar.Visible = false;
                    if (t.IsCanceled || t.IsFaulted && t.Exception?.InnerException is OperationCanceledException)
                        scanLabel.Text = "Scan cancelled";
                    else if (t.IsFaulted)
                    {
                        scanLabel.Text = "Scan failed";
                        Util.Log("scan: " + t.Exception);
                    }
                    else
                    {
                        var r = t.Result;
                        Scans[path] = r;
                        if (path.Length <= 3) Task.Run(() => ScanHistory.Save(r));
                        scanLabel.Text = "Scanned " + r.Root.Files.ToString("N0") + " files in " + (r.Took.TotalSeconds < 60 ? r.Took.TotalSeconds.ToString("0") + "s" : Util.Hm(r.Took));
                        RefreshDrives();
                        CurrentKey = path;
                    }
                    current?.OnScanChanged();
                }));
            });
        }

        void UpdateProgress()
        {
            if (scanProgress == null) return;
            var cur = scanProgress.Current ?? "";
            if (cur.Length > 60) cur = "..." + cur.Substring(cur.Length - 57);
            scanLabel.Text = "Scanning: " + scanProgress.Files.ToString("N0") + " files, " + Util.Size(scanProgress.Bytes) + "   " + cur;
        }

        /// <summary>Sends items to the Recycle Bin after a confirmation, updates the scan tree, and logs each one.</summary>
        public long RecycleNodes(List<Node> nodes, IWin32Window owner)
        {
            nodes = nodes.Where(n => Classifier.Classify(n.FullPath, n.IsDir).CanDelete).ToList();
            if (nodes.Count == 0) { MessageBox.Show(owner, "Nothing to delete. System files and never-touch folders are skipped.", "Storage manager"); return 0; }
            long total = nodes.Sum(n => n.Size);
            bool external = nodes.Any(n => { var d = drives.FirstOrDefault(x => x.Root.Equals(Path.GetPathRoot(n.FullPath), StringComparison.OrdinalIgnoreCase)); return d != null && d.External; });
            var msg = (nodes.Count == 1 ? "Delete \"" + nodes[0].Name + "\"" : "Delete " + nodes.Count + " items") + " (" + Util.Size(total) + ")?\n\n" +
                      (external ? "This is an external drive, which has no Recycle Bin, so this can't be undone." : "They go to the Recycle Bin, so you can restore them if needed.");
            if (MessageBox.Show(owner, msg, "Confirm delete", MessageBoxButtons.YesNo, external ? MessageBoxIcon.Warning : MessageBoxIcon.Question) != DialogResult.Yes) return 0;
            long freed = 0;
            var failed = new List<string>();
            Cursor = Cursors.WaitCursor;
            foreach (var n in nodes)
            {
                var path = n.FullPath;
                string err;
                if (Deleter.Recycle(path, out err))
                {
                    freed += n.Size;
                    ActionLog.Add("Recycle", "Deleted " + n.Name, path, n.Size);
                    Scanner.RemoveNode(n);
                }
                else failed.Add(n.Name + (err != null ? " (" + err + ")" : ""));
            }
            Cursor = Cursors.Default;
            if (failed.Count > 0) MessageBox.Show(owner, "Some items couldn't be deleted, usually because they're in use:\n\n" + string.Join("\n", failed.Take(10)), "Storage manager");
            RefreshDrives();
            return freed;
        }
    }
}
