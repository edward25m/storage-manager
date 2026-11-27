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
    public class DuplicatesPage : Page
    {
        readonly ListView list;
        readonly System.Windows.Forms.Label scopeLabel, status;
        readonly NumericUpDown minSize;
        readonly Button findBtn, cancelBtn, delBtn;
        string scope;
        List<DupGroup> groups;
        CancellationTokenSource cts;
        bool filling;

        public DuplicatesPage()
        {
            var header = new Panel { Dock = DockStyle.Top, Height = Dpi.S(96) };
            header.Controls.Add(new System.Windows.Forms.Label { Text = "Duplicates", Font = Theme.H1, AutoSize = true, Location = new Point(0, 0) });
            scopeLabel = new System.Windows.Forms.Label { AutoSize = true, Location = new Point(Dpi.S(2), Dpi.S(38)), ForeColor = Theme.Muted };
            header.Controls.Add(scopeLabel);
            var row = Theme.Row(); row.Location = new Point(0, Dpi.S(62));
            var choose = Theme.Button("Choose folder..."); choose.Click += (s, e) => ChooseFolder();
            var whole = Theme.Button("Whole drive"); whole.Click += (s, e) => { scope = Main.CurrentKey != null ? Path.GetPathRoot(Main.CurrentKey) : Util.SystemDrive; UpdateScope(); };
            row.Controls.Add(choose); row.Controls.Add(whole);
            row.Controls.Add(new System.Windows.Forms.Label { Text = "Ignore files under", AutoSize = true, Margin = new Padding(Dpi.S(10), Dpi.S(5), Dpi.S(6), 0) });
            minSize = new NumericUpDown { Minimum = 0, Maximum = 10000, Value = 1, Width = Dpi.S(60), Margin = new Padding(0, Dpi.S(2), Dpi.S(4), 0) };
            row.Controls.Add(minSize);
            row.Controls.Add(new System.Windows.Forms.Label { Text = "MB", AutoSize = true, Margin = new Padding(0, Dpi.S(5), Dpi.S(14), 0) });
            findBtn = Theme.Button("Find duplicates", true); findBtn.Click += (s, e) => Find();
            cancelBtn = Theme.Button("Cancel"); cancelBtn.Visible = false; cancelBtn.Click += (s, e) => cts?.Cancel();
            row.Controls.Add(findBtn); row.Controls.Add(cancelBtn);
            header.Controls.Add(row);

            list = Theme.List(("Name", 260), ("Size", 90), ("Modified", 110), ("Folder", 420));
            list.CheckBoxes = true;
            list.ShowGroups = true;
            list.SmallImageList = Icons.List;
            list.ItemCheck += OnItemCheck;
            list.ItemChecked += (s, e) => { if (!filling) UpdateStatus(); };
            list.DoubleClick += (s, e) => { if (list.SelectedItems.Count > 0) Util.ShowInExplorer(((DupFile)list.SelectedItems[0].Tag).Path); };

            var bottom = Theme.Row(); bottom.Dock = DockStyle.Bottom; bottom.AutoSize = false; bottom.Height = Dpi.S(46); bottom.Padding = new Padding(0, Dpi.S(10), 0, 0);
            delBtn = Theme.Button("Delete ticked copies", true); delBtn.Click += (s, e) => DeleteChecked();
            var reset = Theme.Button("Reset suggestions"); reset.Click += (s, e) => { if (groups != null) { foreach (var g in groups) Duplicates.PickKeeper(g); Fill(); } };
            status = new System.Windows.Forms.Label { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(Dpi.S(8), Dpi.S(7), 0, 0) };
            bottom.Controls.AddRange(new Control[] { delBtn, reset, status });

            var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(Dpi.S(2)) };
            card.Controls.Add(list);
            Controls.Add(card);
            Controls.Add(bottom);
            Controls.Add(header);
        }

        public override void OnShow(object arg)
        {
            if (arg is string s && s.Length > 0) { scope = s; UpdateScope(); Find(); return; }
            if (scope == null) scope = Main.CurrentKey ?? Util.SystemDrive;
            UpdateScope();
        }

        void UpdateScope()
        {
            scopeLabel.Text = "Looking in " + scope + ". Only files with exactly the same content count. One copy in each group is always kept.";
        }

        void ChooseFolder()
        {
            using (var d = new FolderBrowserDialog { Description = "Choose a folder to search for duplicates", SelectedPath = scope ?? "" })
                if (d.ShowDialog(this) == DialogResult.OK) { scope = d.SelectedPath; UpdateScope(); }
        }

        void Find()
        {
            if (cts != null || scope == null) return;
            cts = new CancellationTokenSource();
            var ct = cts.Token;
            findBtn.Visible = false; cancelBtn.Visible = true;
            list.Items.Clear(); list.Groups.Clear();
            var prog = new DupProgress();
            var timer = new System.Windows.Forms.Timer { Interval = 300 };
            timer.Tick += (s, e) =>
            {
                status.Text = prog.Stage == 1 ? "Listing files... " + prog.Done.ToString("N0")
                            : prog.Stage == 2 ? "Quick check " + prog.Done.ToString("N0") + " of " + prog.Total.ToString("N0")
                            : "Comparing content " + prog.Done.ToString("N0") + " of " + prog.Total.ToString("N0");
            };
            timer.Start();
            long min = (long)minSize.Value * 1024 * 1024;
            var root = scope;
            var scan = Main.ScanFor(root);
            Task.Run(() =>
            {
                IEnumerable<string> files;
                if (scan != null)
                {
                    var n = scan.Root.Find(root) ?? scan.Root;
                    files = Scanner.AllFiles(n).Where(f => f.Size >= Math.Max(min, 1)).Select(f => f.FullPath).ToList();
                }
                else files = Deleter.SafeEnumFiles(root);
                return Duplicates.Find(files, Math.Max(min, 1), prog, ct);
            }, ct).ContinueWith(t => BeginInvoke(new Action(() =>
            {
                timer.Stop(); timer.Dispose();
                cts = null;
                findBtn.Visible = true; cancelBtn.Visible = false;
                if (t.IsCanceled || t.IsFaulted && t.Exception?.InnerException is OperationCanceledException) { status.Text = "Cancelled."; return; }
                if (t.IsFaulted) { status.Text = "Something went wrong: " + t.Exception?.InnerException?.Message; return; }
                groups = t.Result;
                Fill();
            })));
        }

        void Fill()
        {
            filling = true;
            list.BeginUpdate();
            list.Items.Clear();
            list.Groups.Clear();
            foreach (var g in groups.Take(1000))
            {
                var lg = new ListViewGroup(g.Files.Count + " copies of " + Path.GetFileName(g.Files[0].Path) + "  ·  " + Util.Size(g.Files[0].Length) + " each  ·  " + Util.Size(g.Wasted) + " wasted") { Tag = g };
                list.Groups.Add(lg);
                foreach (var f in g.Files)
                {
                    var it = new ListViewItem(new[] { Path.GetFileName(f.Path) + (f.Keep ? "   (keep)" : ""), Util.Size(f.Length), f.Modified.ToString("d MMM yyyy"), Path.GetDirectoryName(f.Path) })
                    { Tag = f, Group = lg, Checked = !f.Keep, ImageIndex = 1 };
                    list.Items.Add(it);
                }
            }
            list.EndUpdate();
            filling = false;
            UpdateStatus();
        }

        void OnItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (filling) return;
            var it = list.Items[e.Index];
            var f = (DupFile)it.Tag;
            var g = (DupGroup)it.Group.Tag;
            if (e.NewValue == CheckState.Checked)
            {
                int othersUnticked = it.Group.Items.Cast<ListViewItem>().Count(x => x != it && !x.Checked);
                if (othersUnticked == 0)
                {
                    e.NewValue = CheckState.Unchecked;
                    BeginInvoke(new Action(() => MessageBox.Show(this, "At least one copy has to stay. Untick another copy first if you'd rather keep this one.", "Storage manager")));
                    return;
                }
            }
            f.Keep = e.NewValue == CheckState.Unchecked;
        }

        void UpdateStatus()
        {
            if (groups == null) { status.Text = ""; return; }
            var ticked = list.CheckedItems.Cast<ListViewItem>().Select(x => (DupFile)x.Tag).ToList();
            status.Text = groups.Count.ToString("N0") + " groups · " + Util.Size(groups.Sum(g => g.Wasted)) + " wasted in total · " + ticked.Count + " copies ticked (" + Util.Size(ticked.Sum(x => x.Length)) + ")";
        }

        void DeleteChecked()
        {
            if (groups == null) return;
            var ticked = list.CheckedItems.Cast<ListViewItem>().Select(x => (DupFile)x.Tag).ToList();
            if (ticked.Count == 0) { MessageBox.Show(this, "Tick the copies you want to delete.", "Storage manager"); return; }
            // safety: never delete every copy of a group
            foreach (var g in groups)
                if (g.Files.All(f => ticked.Contains(f))) { MessageBox.Show(this, "One group has every copy ticked. Untick one copy first.", "Storage manager"); return; }
            long total = ticked.Sum(x => x.Length);
            if (MessageBox.Show(this, "Delete " + ticked.Count + " duplicate copies (" + Util.Size(total) + ")?\n\nThey go to the Recycle Bin. One copy of each file is kept.", "Confirm delete", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Cursor = Cursors.WaitCursor;
            long freed = 0; int failed = 0;
            foreach (var f in ticked)
            {
                string err;
                if (Deleter.Recycle(f.Path, out err))
                {
                    freed += f.Length;
                    ActionLog.Add("Recycle", "Deleted duplicate " + Path.GetFileName(f.Path), f.Path, f.Length);
                    foreach (var g in groups) g.Files.Remove(f);
                    var s = Main.ScanFor(f.Path);
                    var n = s?.Root.Find(f.Path);
                    if (n != null) Scanner.RemoveNode(n);
                }
                else failed++;
            }
            groups = groups.Where(g => g.Files.Count > 1).ToList();
            Cursor = Cursors.Default;
            Fill();
            Main.RefreshDrives();
            MessageBox.Show(this, "Freed " + Util.Size(freed) + "." + (failed > 0 ? "\n" + failed + " files couldn't be deleted (in use)." : ""), "Storage manager");
        }
    }
}
