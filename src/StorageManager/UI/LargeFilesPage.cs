using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using StorageManager.Core;

namespace StorageManager.UI
{
    public class LargeFilesPage : Page
    {
        readonly ListView list;
        readonly NumericUpDown minSize;
        readonly ComboBox age;
        readonly System.Windows.Forms.Label scopeLabel, sumLabel;
        string scope;

        public LargeFilesPage()
        {
            var header = new Panel { Dock = DockStyle.Top, Height = Dpi.S(92) };
            header.Controls.Add(new System.Windows.Forms.Label { Text = "Large files", Font = Theme.H1, AutoSize = true, Location = new Point(0, 0) });
            scopeLabel = new System.Windows.Forms.Label { AutoSize = true, Location = new Point(Dpi.S(2), Dpi.S(38)), ForeColor = Theme.Muted };
            header.Controls.Add(scopeLabel);
            var row = Theme.Row(); row.Location = new Point(0, Dpi.S(60));
            row.Controls.Add(new System.Windows.Forms.Label { Text = "Bigger than", AutoSize = true, Margin = new Padding(0, Dpi.S(5), Dpi.S(6), 0) });
            minSize = new NumericUpDown { Minimum = 10, Maximum = 100000, Increment = 100, Value = Settings.GetInt("largeMin", 500), Width = Dpi.S(80), Margin = new Padding(0, Dpi.S(2), Dpi.S(4), 0) };
            minSize.ValueChanged += (s, e) => { Settings.Set("largeMin", ((int)minSize.Value).ToString()); Fill(); };
            row.Controls.Add(minSize);
            row.Controls.Add(new System.Windows.Forms.Label { Text = "MB", AutoSize = true, Margin = new Padding(0, Dpi.S(5), Dpi.S(18), 0) });
            row.Controls.Add(new System.Windows.Forms.Label { Text = "Not changed for", AutoSize = true, Margin = new Padding(0, Dpi.S(5), Dpi.S(6), 0) });
            age = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = Dpi.S(130), Margin = new Padding(0, Dpi.S(2), Dpi.S(12), 0) };
            age.Items.AddRange(new object[] { "Any time", "3 months", "6 months", "1 year", "2 years" });
            age.SelectedIndex = 0;
            age.SelectedIndexChanged += (s, e) => Fill();
            row.Controls.Add(age);
            header.Controls.Add(row);

            list = Theme.List(("Name", 280), ("Size", 90), ("Modified", 110), ("Label", 90), ("Folder", 380));
            list.CheckBoxes = true;
            list.SmallImageList = Icons.List;
            list.ItemCheck += (s, e) =>
            {
                var n = (Node)list.Items[e.Index].Tag;
                if (e.NewValue == CheckState.Checked && !Classifier.Classify(n.FullPath, false).CanDelete) e.NewValue = CheckState.Unchecked;
            };
            list.ItemChecked += (s, e) => UpdateSum();
            list.DoubleClick += (s, e) => { if (list.SelectedItems.Count > 0) Util.ShowInExplorer(((Node)list.SelectedItems[0].Tag).FullPath); };

            var bottom = Theme.Row(); bottom.Dock = DockStyle.Bottom; bottom.AutoSize = false; bottom.Height = Dpi.S(46); bottom.Padding = new Padding(0, Dpi.S(10), 0, 0);
            var del = Theme.Button("Delete ticked", true); del.Click += (s, e) => DeleteChecked();
            var show = Theme.Button("Show in File Explorer"); show.Click += (s, e) => { if (list.SelectedItems.Count > 0) Util.ShowInExplorer(((Node)list.SelectedItems[0].Tag).FullPath); };
            sumLabel = new System.Windows.Forms.Label { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(Dpi.S(8), Dpi.S(7), 0, 0) };
            bottom.Controls.AddRange(new Control[] { del, show, sumLabel });

            var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(Dpi.S(2)) };
            card.Controls.Add(list);
            Controls.Add(card);
            Controls.Add(bottom);
            Controls.Add(header);
        }

        public override void OnShow(object arg)
        {
            if (arg is string s) scope = s;
            else if (scope == null || Main.ScanFor(scope) == null) scope = Main.CurrentKey;
            Fill();
        }

        public override void OnScanChanged() { if (scope == null || Main.ScanFor(scope) == null) scope = Main.CurrentKey; Fill(); }

        void Fill()
        {
            list.BeginUpdate();
            list.Items.Clear();
            var scan = scope != null ? Main.ScanFor(scope) : null;
            if (scan == null)
            {
                scopeLabel.Text = Main.Scanning ? "Scanning... the list appears when it's done." : "Scan a drive first (button at the top).";
                list.EndUpdate();
                UpdateSum();
                return;
            }
            var node = scan.Root.Find(scope) ?? scan.Root;
            scopeLabel.Text = "In " + node.FullPath + ". System files are shown but can't be ticked.";
            long min = (long)minSize.Value * 1024 * 1024;
            int[] months = { 0, 3, 6, 12, 24 };
            var cutoff = months[age.SelectedIndex] == 0 ? DateTime.MaxValue : DateTime.Now.AddMonths(-months[age.SelectedIndex]);
            foreach (var f in Scanner.AllFiles(node).Where(x => x.Size >= min && x.ModifiedLocal <= cutoff).OrderByDescending(x => x.Size).Take(2000))
            {
                var path = f.FullPath;
                var it = new ListViewItem(new[] { f.Name, Util.Size(f.Size), f.ModifiedLocal == DateTime.MinValue ? "" : f.ModifiedLocal.ToString("d MMM yyyy"), "", Path.GetDirectoryName(path) }) { Tag = f, ImageIndex = 1 };
                var v = Classifier.Classify(path, false);
                Theme.SetLabelCell(it, 3, v.Label);
                it.ToolTipText = v.Reason;
                list.Items.Add(it);
            }
            list.ShowItemToolTips = true;
            list.EndUpdate();
            UpdateSum();
        }

        void UpdateSum()
        {
            var ticked = list.CheckedItems.Cast<ListViewItem>().Select(i => (Node)i.Tag).ToList();
            sumLabel.Text = list.Items.Count + " files" + (ticked.Count > 0 ? " · " + ticked.Count + " ticked (" + Util.Size(ticked.Sum(x => x.Size)) + ")" : "");
        }

        void DeleteChecked()
        {
            var nodes = list.CheckedItems.Cast<ListViewItem>().Select(i => (Node)i.Tag).ToList();
            if (nodes.Count == 0) { MessageBox.Show(this, "Tick the files you want to delete first.", "Storage manager"); return; }
            if (Main.RecycleNodes(nodes, this) > 0) Fill();
        }
    }
}
