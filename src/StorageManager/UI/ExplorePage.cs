using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using StorageManager.Core;

namespace StorageManager.UI
{
    public class ExplorePage : Page
    {
        readonly TreeView tree;
        readonly Treemap map;
        readonly ListView list;
        readonly System.Windows.Forms.Label pathLabel, info, empty;
        readonly Button upBtn, deleteBtn, openBtn, protectBtn;
        ScanResult scan;
        Node current;
        bool syncingTree;

        public ExplorePage()
        {
            var header = new Panel { Dock = DockStyle.Top, Height = Dpi.S(44) };
            header.Controls.Add(new System.Windows.Forms.Label { Text = "Explore", Font = Theme.H1, AutoSize = true, Location = new Point(0, 0) });
            upBtn = Theme.Button("↑ Up");
            upBtn.Location = new Point(Dpi.S(110), Dpi.S(4));
            upBtn.Click += (s, e) => { if (current?.Parent != null) Show(current.Parent); };
            header.Controls.Add(upBtn);
            pathLabel = new System.Windows.Forms.Label { AutoSize = true, Location = new Point(Dpi.S(190), Dpi.S(10)), ForeColor = Theme.Muted, Font = Theme.Font };
            header.Controls.Add(pathLabel);

            var split = new SplitContainer { Dock = DockStyle.Fill, BackColor = Theme.Border, FixedPanel = FixedPanel.Panel1 };
            split.Panel1.BackColor = Color.White; split.Panel2.BackColor = Color.White;
            tree = new TreeView { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Font = Theme.Font, HideSelection = false, ShowLines = false, FullRowSelect = true, ItemHeight = Dpi.S(24) };
            tree.BeforeExpand += (s, e) => Populate(e.Node);
            tree.AfterSelect += (s, e) => { if (!syncingTree && e.Node?.Tag is Node n) Show(n, false); };
            split.Panel1.Controls.Add(tree);

            var right = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, BackColor = Theme.Border };
            right.Panel1.BackColor = Color.White; right.Panel2.BackColor = Color.White;
            map = new Treemap { Dock = DockStyle.Fill };
            map.NodeClicked += n => SelectInList(n);
            map.NodeDoubleClicked += n => { if (n.IsDir) Show(n); else SelectInList(n); };
            right.Panel1.Controls.Add(map);

            list = Theme.List(("Name", 240), ("Size", 80), ("Share", 60), ("Files", 70), ("Modified", 100), ("Label", 90));
            list.MultiSelect = true;
            list.SmallImageList = Icons.List;
            list.HeaderStyle = ColumnHeaderStyle.Clickable;
            list.ColumnClick += (s, e) => Sort(e.Column);
            list.DoubleClick += (s, e) => { var n = Selected().FirstOrDefault(); if (n != null && n.IsDir) Show(n); else if (n != null) Util.ShowInExplorer(n.FullPath); };
            list.SelectedIndexChanged += (s, e) => UpdateInfo();
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) DeleteSelected(); if (e.KeyCode == Keys.Back) upBtn.PerformClick(); };
            list.ContextMenuStrip = BuildMenu();

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = Dpi.S(74), Padding = new Padding(Dpi.S(8), Dpi.S(8), Dpi.S(8), Dpi.S(4)), BackColor = Color.White };
            info = new System.Windows.Forms.Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, Font = Theme.Font };
            var btns = Theme.Row(); btns.Dock = DockStyle.Bottom; btns.Height = Dpi.S(34); btns.AutoSize = false;
            deleteBtn = Theme.Button("Delete"); deleteBtn.Click += (s, e) => DeleteSelected();
            openBtn = Theme.Button("Show in File Explorer"); openBtn.Click += (s, e) => { var n = Selected().FirstOrDefault() ?? current; if (n != null) Util.ShowInExplorer(n.FullPath); };
            protectBtn = Theme.Button("Add to never-touch list"); protectBtn.Click += (s, e) => Protect();
            btns.Controls.AddRange(new Control[] { deleteBtn, openBtn, protectBtn });
            bottom.Controls.Add(info);
            bottom.Controls.Add(btns);
            right.Panel2.Controls.Add(list);
            right.Panel2.Controls.Add(bottom);
            split.Panel2.Controls.Add(right);

            empty = new System.Windows.Forms.Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted, Font = Theme.H2, Text = "Scan a drive first. Then you can click down from the drive to every single file.", Visible = false };

            Controls.Add(split);
            Controls.Add(empty);
            Controls.Add(header);
            bool sized = false;
            Resize += (s, e) =>
            {
                if (sized || Width < Dpi.S(700) || Height < Dpi.S(400)) return;
                sized = true;
                try { split.SplitterDistance = Dpi.S(260); right.SplitterDistance = (int)(right.Height * 0.42); } catch { sized = false; }
            };
        }

        ContextMenuStrip BuildMenu()
        {
            var m = new ContextMenuStrip();
            m.Items.Add("Open", null, (s, e) => { var n = Selected().FirstOrDefault(); if (n != null) { if (n.IsDir) Show(n); else Util.Open(n.FullPath); } });
            m.Items.Add("Show in File Explorer", null, (s, e) => { var n = Selected().FirstOrDefault(); if (n != null) Util.ShowInExplorer(n.FullPath); });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Find large files here", null, (s, e) => { var n = Selected().FirstOrDefault(x => x.IsDir); if (n != null) Main.Navigate("large", n.FullPath); });
            m.Items.Add("Find duplicates here", null, (s, e) => { var n = Selected().FirstOrDefault(x => x.IsDir); if (n != null) Main.Navigate("dupes", n.FullPath); });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Add to never-touch list", null, (s, e) => Protect());
            m.Items.Add("Delete", null, (s, e) => DeleteSelected());
            return m;
        }

        public override void OnShow(object arg)
        {
            var path = arg as string;
            if (path != null)
            {
                var s = Main.ScanFor(path);
                if (s != null)
                {
                    SetScan(s);
                    var n = s.Root.Find(path);
                    if (n != null) { if (n.IsDir) Show(n); else { Show(n.Parent); SelectInList(n); } return; }
                }
                else if (!Main.Scanning) { Main.StartScan(path); }
            }
            OnScanChanged();
        }

        public override void OnScanChanged()
        {
            var s = Main.CurrentScan ?? (Main.CurrentKey != null ? Main.ScanFor(Main.CurrentKey) : null);
            if (s != scan) SetScan(s);
            else if (current != null) Show(current, false);
            empty.Visible = scan == null;
            if (scan == null) empty.Text = Main.Scanning ? "Scanning... the map appears when it's done." : "Scan a drive first. Then you can click down from the drive to every single file.";
        }

        void SetScan(ScanResult s)
        {
            scan = s;
            tree.Nodes.Clear();
            empty.Visible = s == null;
            if (s == null) { current = null; map.Root = null; list.Items.Clear(); return; }
            var rootNode = MakeTreeNode(s.Root);
            tree.Nodes.Add(rootNode);
            rootNode.Expand();
            Show(s.Root);
        }

        TreeNode MakeTreeNode(Node n)
        {
            var t = new TreeNode(n.Name + "   " + Util.Size(n.Size)) { Tag = n };
            if (n.Children != null && n.Children.Any(c => c.IsDir)) t.Nodes.Add(new TreeNode("...") { Tag = null });
            if (n.Denied) t.ForeColor = Theme.Muted;
            return t;
        }

        void Populate(TreeNode t)
        {
            if (t.Nodes.Count == 1 && t.Nodes[0].Tag == null)
            {
                t.Nodes.Clear();
                var n = (Node)t.Tag;
                tree.BeginUpdate();
                foreach (var c in n.Children.Where(c => c.IsDir)) t.Nodes.Add(MakeTreeNode(c));
                tree.EndUpdate();
            }
        }

        void Show(Node n, bool syncTree = true)
        {
            if (n == null) return;
            if (!n.IsDir) n = n.Parent;
            current = n;
            pathLabel.Text = n.FullPath + "   ·   " + Util.Size(n.Size) + "   ·   " + n.Files.ToString("N0") + " files";
            upBtn.Enabled = n.Parent != null;
            map.Root = n;
            FillList();
            if (syncTree) SyncTree(n);
            UpdateInfo();
        }

        void SyncTree(Node n)
        {
            var chain = new List<Node>();
            for (var x = n; x != null; x = x.Parent) chain.Insert(0, x);
            if (tree.Nodes.Count == 0) return;
            var t = tree.Nodes[0];
            syncingTree = true;
            for (int i = 1; i < chain.Count; i++)
            {
                Populate(t);
                t.Expand();
                TreeNode next = null;
                foreach (TreeNode c in t.Nodes) if (c.Tag == chain[i]) { next = c; break; }
                if (next == null) break;
                t = next;
            }
            tree.SelectedNode = t;
            t.EnsureVisible();
            syncingTree = false;
        }

        int sortCol = 1; bool sortAsc;

        void Sort(int col)
        {
            if (sortCol == col) sortAsc = !sortAsc; else { sortCol = col; sortAsc = col == 0; }
            FillList();
        }

        void FillList()
        {
            list.BeginUpdate();
            list.Items.Clear();
            if (current?.Children != null)
            {
                IEnumerable<Node> items = current.Children;
                switch (sortCol)
                {
                    case 0: items = sortAsc ? items.OrderBy(x => x.Name) : items.OrderByDescending(x => x.Name); break;
                    case 3: items = sortAsc ? items.OrderBy(x => x.Files) : items.OrderByDescending(x => x.Files); break;
                    case 4: items = sortAsc ? items.OrderBy(x => x.Modified) : items.OrderByDescending(x => x.Modified); break;
                    default: items = sortAsc ? items.OrderBy(x => x.Size) : items.OrderByDescending(x => x.Size); break;
                }
                foreach (var c in items.Take(5000))
                {
                    var pct = current.Size > 0 ? c.Size * 100.0 / current.Size : 0;
                    var it = new ListViewItem(new[]
                    {
                        c.Name + (c.Denied ? "  (can't read)" : c.Reparse ? "  (link)" : ""),
                        Util.Size(c.Size), pct.ToString(pct < 10 ? "0.0" : "0") + "%",
                        c.IsDir ? c.Files.ToString("N0") : "", c.ModifiedLocal == DateTime.MinValue ? "" : c.ModifiedLocal.ToString("d MMM yyyy"), ""
                    }) { Tag = c, ImageIndex = c.IsDir ? 0 : 1 };
                    Theme.SetLabelCell(it, 5, Classifier.Classify(c.FullPath, c.IsDir).Label);
                    list.Items.Add(it);
                }
            }
            list.EndUpdate();
        }

        void SelectInList(Node n)
        {
            if (n.Parent != current) Show(n.Parent);
            foreach (ListViewItem it in list.Items)
            {
                it.Selected = it.Tag == n;
                if (it.Selected) it.EnsureVisible();
            }
            list.Focus();
        }

        List<Node> Selected() => list.SelectedItems.Cast<ListViewItem>().Select(i => (Node)i.Tag).ToList();

        void UpdateInfo()
        {
            var sel = Selected();
            if (sel.Count == 0)
            {
                info.Text = current == null ? "" : "Select an item to see whether it's safe to delete. Double-click a folder to go inside.";
                deleteBtn.Enabled = false;
                return;
            }
            if (sel.Count == 1)
            {
                var n = sel[0];
                var v = Classifier.Classify(n.FullPath, n.IsDir);
                info.Text = n.Name + " · " + Util.Size(n.Size) + "\n" + Theme.LabelText(v.Label) + ": " + v.Reason;
                info.ForeColor = v.Label == Core.Label.Safe ? Theme.SafeFg : v.Label == Core.Label.Review ? Theme.ReviewFg : Theme.Muted;
                deleteBtn.Enabled = v.CanDelete;
            }
            else
            {
                long total = sel.Sum(x => x.Size);
                int blocked = sel.Count(x => !Classifier.Classify(x.FullPath, x.IsDir).CanDelete);
                info.Text = sel.Count + " items · " + Util.Size(total) + (blocked > 0 ? "\n" + blocked + " of them are system or never-touch items and will be skipped." : "");
                info.ForeColor = Theme.Muted;
                deleteBtn.Enabled = blocked < sel.Count;
            }
        }

        void DeleteSelected()
        {
            var sel = Selected();
            if (sel.Count == 0) return;
            long freed = Main.RecycleNodes(sel, this);
            if (freed > 0) Show(current);
        }

        void Protect()
        {
            var n = Selected().FirstOrDefault(x => x.IsDir) ?? current;
            if (n == null) return;
            Settings.AddNeverTouch(n.FullPath);
            MessageBox.Show(this, "\"" + n.FullPath + "\" is now on your never-touch list. Nothing inside it will be suggested for deletion.", "Storage manager");
            FillList();
        }
    }
}
