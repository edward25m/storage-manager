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
            Padding = new Padding(Dpi.S(20), Dpi.S(16), Dpi.S(20), Dpi.S(16));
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
        Panel nav, host, top, updateBar;
        Integration.UpdateInfo pendingUpdate;
        ComboBox driveBox;
        Button scanBtn, cancelBtn;
        System.Windows.Forms.Label scanLabel;
        ProgressBar scanBar;
        string currentPageKey = "overview";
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
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Util.ExePath); } catch { }
            Size = new Size(Dpi.S(1180), Dpi.S(760));
            progressTimer.Tick += (s, e) => UpdateProgress();
            Load += OnLoad;
            FormClosing += (s, e) => scanCts?.Cancel();
            BuildUi();
        }

        /// <summary>Builds every control. Called again when the window moves to a screen with different scaling, so it stays sharp.</summary>
        void BuildUi()
        {
            SuspendLayout();
            Font = Theme.Font;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            MinimumSize = new Size(Dpi.S(940), Dpi.S(600));

            // ----- left navigation -----
            nav = new Panel { Dock = DockStyle.Left, Width = Dpi.S(200), BackColor = Theme.NavBg, Padding = new Padding(Dpi.S(10), Dpi.S(14), Dpi.S(10), Dpi.S(10)) };
            nav.Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, nav.Width - 1, 0, nav.Width - 1, nav.Height); };
            var title = new System.Windows.Forms.Label { Text = "Storage manager", Font = Theme.H2, ForeColor = Theme.Text, AutoSize = false, Height = Dpi.S(34), Dock = DockStyle.Top, Padding = new Padding(Dpi.S(6), Dpi.S(4), 0, 0) };
            var navList = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.NavBg, Padding = new Padding(0, Dpi.S(6), 0, 0) };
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
            top = new Panel { Dock = DockStyle.Top, Height = Dpi.S(54), BackColor = Theme.Bg, Padding = new Padding(Dpi.S(20), Dpi.S(12), Dpi.S(20), Dpi.S(8)) };
            top.Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 0, top.Height - 1, top.Width, top.Height - 1); };
            var topRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Bg };
            driveBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = Dpi.S(260), Font = Theme.Font, Margin = new Padding(0, Dpi.S(2), Dpi.S(10), 0) };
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
            scanBar = new ProgressBar { Style = ProgressBarStyle.Marquee, Width = Dpi.S(120), Height = Dpi.S(8), Visible = false, Margin = new Padding(Dpi.S(6), Dpi.S(12), Dpi.S(10), 0) };
            scanLabel = new System.Windows.Forms.Label { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(Dpi.S(4), Dpi.S(7), 0, 0), Font = Theme.Font };
            topRow.Controls.AddRange(new Control[] { driveBox, scanBtn, cancelBtn, scanBar, scanLabel });
            top.Controls.Add(topRow);

            updateBar = new Panel { Dock = DockStyle.Top, Height = Dpi.S(44), BackColor = Theme.AccentLight, Padding = new Padding(Dpi.S(20), Dpi.S(8), Dpi.S(20), Dpi.S(6)), Visible = false };
            var updText = new System.Windows.Forms.Label { Dock = DockStyle.Fill, ForeColor = Theme.ProtFg, TextAlign = ContentAlignment.MiddleLeft, Tag = "text" };
            var updBtn = Theme.Button("Update now", true); updBtn.Dock = DockStyle.Right;
            updBtn.Click += (s, e) => { if (pendingUpdate != null) RunUpdate(pendingUpdate); };
            var laterBtn = Theme.Button("Later"); laterBtn.Dock = DockStyle.Right;
            laterBtn.Click += (s, e) => updateBar.Visible = false;
            updateBar.Controls.Add(updText); updateBar.Controls.Add(laterBtn); updateBar.Controls.Add(updBtn);
            host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            Controls.Add(host);
            Controls.Add(updateBar);
            Controls.Add(top);
            Controls.Add(nav);
            if (scanCts != null) { scanBtn.Visible = false; cancelBtn.Visible = true; scanBar.Visible = true; }
            if (pendingUpdate != null) ShowUpdateBar(pendingUpdate);
            ResumeLayout(true);
        }

        const int WM_DPICHANGED = 0x02E0;

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DPICHANGED)
            {
                int dpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                var r = (RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(RECT));
                if (dpi != Dpi.Value)
                {
                    Dpi.Init(dpi);
                    Theme.Init();
                    var keep = currentPageKey;
                    SuspendLayout();
                    foreach (Control c in Controls.Cast<Control>().ToList()) c.Dispose();
                    Controls.Clear();
                    pages.Clear();
                    navButtons.Clear();
                    current = null;
                    BuildUi();
                    Bounds = new Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                    ResumeLayout(true);
                    if (IsHandleCreated && Visible) { RefreshDrives(); Navigate(keep); }
                }
                else Bounds = new Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        void AddNav(FlowLayoutPanel list, string key, string glyph, string text, Page page)
        {
            page.Main = this;
            pages[key] = page;
            var b = new Button
            {
                Text = "   " + text,
                Width = Dpi.S(178), Height = Dpi.S(36),
                FlatStyle = FlatStyle.Flat,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = Theme.Font,
                ForeColor = Theme.Text,
                BackColor = Theme.NavBg,
                Margin = new Padding(0, 0, 0, Dpi.S(2)),
                Cursor = Cursors.Hand,
                Tag = glyph,
                Padding = new Padding(Dpi.S(26), 0, 0, 0),
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(232, 237, 243);
            b.Paint += (s, e) =>
            {
                TextRenderer.DrawText(e.Graphics, (string)b.Tag, Theme.Icon, new Rectangle(Dpi.S(10), 0, Dpi.S(24), b.Height), b.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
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
            currentPageKey = key;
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
            Shown += (s2, e2) =>
            {
                BeginInvoke(new Action(FirstRun));
                if (StartupCommand == "--after-update")
                    BeginInvoke(new Action(() => MessageBox.Show(this, "Storage manager was updated to version " + Integration.VersionText + ".", "Storage manager", MessageBoxButtons.OK, MessageBoxIcon.Information)));
                else if (Integration.ShouldAutoCheck)
                    Task.Run(() => Integration.CheckForUpdate()).ContinueWith(t => { if (t.Result != null) BeginInvoke(new Action(() => ShowUpdateBar(t.Result))); });
            };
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

        void ShowUpdateBar(Integration.UpdateInfo info)
        {
            pendingUpdate = info;
            foreach (Control c in updateBar.Controls) if (c.Tag as string == "text") c.Text = "Version " + info.Version + " is available (you have " + Integration.VersionText + "). It downloads and installs here; your settings and history are kept.";
            updateBar.Visible = true;
        }

        public void RunUpdate(Integration.UpdateInfo info)
        {
            if (scanCts != null) { MessageBox.Show(this, "Wait for the scan to finish (or cancel it), then update.", "Storage manager"); return; }
            using (var d = new UpdateDialog(info)) d.ShowDialog(this);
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
