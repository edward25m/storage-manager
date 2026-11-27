using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using StorageManager.Core;

namespace StorageManager.UI
{
    public class AppsPage : Page
    {
        readonly ListView list;
        readonly TextBox search;
        readonly System.Windows.Forms.Label status;
        List<InstalledApp> apps;
        int sortCol = 1; bool asc;
        bool loading;

        public AppsPage()
        {
            var header = new Panel { Dock = DockStyle.Top, Height = Dpi.S(92) };
            header.Controls.Add(new System.Windows.Forms.Label { Text = "Apps", Font = Theme.H1, AutoSize = true, Location = new Point(0, 0) });
            header.Controls.Add(new System.Windows.Forms.Label { Text = "Installed programs with their size and when you last opened them. Store apps are under De-bloat Windows.", AutoSize = true, Location = new Point(Dpi.S(2), Dpi.S(38)), ForeColor = Theme.Muted });
            search = new TextBox { Location = new Point(Dpi.S(2), Dpi.S(62)), Width = Dpi.S(260) };
            search.TextChanged += (s, e) => Fill();
            header.Controls.Add(search);
            header.Controls.Add(new System.Windows.Forms.Label { Text = "Search", AutoSize = true, Location = new Point(Dpi.S(270), Dpi.S(65)), ForeColor = Theme.Muted });

            list = Theme.List(("Name", 320), ("Size", 90), ("Last used", 110), ("Installed", 100), ("Publisher", 220));
            list.HeaderStyle = ColumnHeaderStyle.Clickable;
            list.ColumnClick += (s, e) => { if (sortCol == e.Column) asc = !asc; else { sortCol = e.Column; asc = e.Column == 0 || e.Column == 4; } Fill(); };
            list.DoubleClick += (s, e) => Uninstall();

            var bottom = Theme.Row(); bottom.Dock = DockStyle.Bottom; bottom.AutoSize = false; bottom.Height = Dpi.S(46); bottom.Padding = new Padding(0, Dpi.S(10), 0, 0);
            var un = Theme.Button("Uninstall", true); un.Click += (s, e) => Uninstall();
            var folder = Theme.Button("Open install folder"); folder.Click += (s, e) => { var a = Sel(); if (a != null && a.InstallLocation.Length > 0) Util.ShowInExplorer(a.InstallLocation); };
            var refresh = Theme.Button("Refresh"); refresh.Click += (s, e) => Load();
            status = new System.Windows.Forms.Label { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(Dpi.S(8), Dpi.S(7), 0, 0) };
            bottom.Controls.AddRange(new Control[] { un, folder, refresh, status });

            var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(Dpi.S(2)) };
            card.Controls.Add(list);
            Controls.Add(card);
            Controls.Add(bottom);
            Controls.Add(header);
        }

        public override void OnShow(object arg) { if (apps == null) Load(); }
        public override void OnScanChanged() { if (apps != null) { FillSizesFromScan(); Fill(); } }

        new void Load()
        {
            if (loading) return;
            loading = true;
            status.Text = "Loading...";
            Task.Run(() => Apps.List()).ContinueWith(t => BeginInvoke(new Action(() =>
            {
                loading = false;
                apps = t.IsFaulted ? new List<InstalledApp>() : t.Result;
                FillSizesFromScan();
                Fill();
            })));
        }

        void FillSizesFromScan()
        {
            foreach (var a in apps)
            {
                if (string.IsNullOrEmpty(a.InstallLocation) || a.InstallLocation.Length <= 3) continue;
                var s = Main.ScanFor(a.InstallLocation);
                var n = s?.Root.Find(a.InstallLocation.TrimEnd('\\'));
                if (n != null && n.Size > 0) { a.Size = n.Size; a.SizeFromScan = true; }
            }
        }

        void Fill()
        {
            if (apps == null) return;
            IEnumerable<InstalledApp> q = apps;
            var f = search.Text.Trim();
            if (f.Length > 0) q = q.Where(a => a.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0 || a.Publisher.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0);
            switch (sortCol)
            {
                case 0: q = asc ? q.OrderBy(a => a.Name) : q.OrderByDescending(a => a.Name); break;
                case 2: q = asc ? q.OrderBy(a => a.LastUsed) : q.OrderByDescending(a => a.LastUsed); break;
                case 3: q = asc ? q.OrderBy(a => a.Installed) : q.OrderByDescending(a => a.Installed); break;
                case 4: q = asc ? q.OrderBy(a => a.Publisher) : q.OrderByDescending(a => a.Publisher); break;
                default: q = asc ? q.OrderBy(a => a.Size) : q.OrderByDescending(a => a.Size); break;
            }
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var a in q)
            {
                var it = new ListViewItem(new[]
                {
                    a.Name, a.Size > 0 ? Util.Size(a.Size) : "?",
                    a.LastUsed == DateTime.MinValue ? "Unknown" : Util.Ago(a.LastUsed),
                    a.Installed == DateTime.MinValue ? "" : a.Installed.ToString("d MMM yyyy"), a.Publisher
                }) { Tag = a };
                if (a.LastUsed != DateTime.MinValue && (DateTime.Now - a.LastUsed).TotalDays > 90) { it.UseItemStyleForSubItems = false; it.SubItems[2].ForeColor = Theme.ReviewFg; }
                list.Items.Add(it);
            }
            list.EndUpdate();
            status.Text = list.Items.Count + " programs · " + Util.Size(apps.Sum(a => a.Size)) + " in total. \"Last used\" in orange means not opened for 3+ months.";
        }

        InstalledApp Sel() => list.SelectedItems.Count > 0 ? (InstalledApp)list.SelectedItems[0].Tag : null;

        void Uninstall()
        {
            var a = Sel();
            if (a == null) { MessageBox.Show(this, "Select a program first.", "Storage manager"); return; }
            if (MessageBox.Show(this, "Uninstall " + a.Name + "?\n\nIts own uninstaller will open. Follow its steps.", "Storage manager", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Cursor = Cursors.WaitCursor;
            Task.Run(() => Apps.Uninstall(a)).ContinueWith(t => BeginInvoke(new Action(() =>
            {
                Cursor = Cursors.Default;
                Load();
                Main.RefreshDrives();
            })));
        }
    }
}
