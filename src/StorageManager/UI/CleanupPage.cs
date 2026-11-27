using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using StorageManager.Core;

namespace StorageManager.UI
{
    public class CleanupPage : Page
    {
        readonly ListView list;
        readonly System.Windows.Forms.Label totalLabel, detailTitle, detailText;
        readonly FlowLayoutPanel detailButtons;
        readonly Button cleanBtn, measureBtn;
        List<CleanupCategory> cats;
        bool busy, measured;

        public CleanupPage()
        {
            var header = new Panel { Dock = DockStyle.Top, Height = Dpi.S(78) };
            header.Controls.Add(new System.Windows.Forms.Label { Text = "Cleanup", Font = Theme.H1, AutoSize = true, Location = new Point(0, 0) });
            totalLabel = new System.Windows.Forms.Label { AutoSize = true, Location = new Point(Dpi.S(2), Dpi.S(40)), ForeColor = Theme.Muted, Font = Theme.Font, Text = "Measuring..." };
            header.Controls.Add(totalLabel);
            var row = Theme.Row(); row.Anchor = AnchorStyles.Top | AnchorStyles.Right; row.Location = new Point(Dpi.S(400), Dpi.S(8));
            measureBtn = Theme.Button("Measure again"); measureBtn.Click += (s, e) => Measure();
            cleanBtn = Theme.Button("Clean selected", true); cleanBtn.Click += (s, e) => Clean();
            row.Controls.AddRange(new Control[] { measureBtn, cleanBtn });
            header.Controls.Add(row);
            header.Resize += (s, e) => row.Left = header.Width - row.Width - Dpi.S(4);

            list = Theme.List(("Item", 330), ("Size", 100), ("Label", 90), ("Details", 360));
            list.CheckBoxes = true;
            list.ShowGroups = true;
            list.ItemCheck += (s, e) =>
            {
                var c = list.Items[e.Index].Tag as CleanupCategory;
                if (c == null || busy) return;
                if (c.Kind == CleanKind.SystemAction) { e.NewValue = CheckState.Unchecked; return; }
                if (c.Kind == CleanKind.ReviewList && e.NewValue == CheckState.Checked && !c.Items.Any(i => i.Checked))
                {
                    e.NewValue = CheckState.Unchecked;
                    BeginInvoke(new Action(() => Review(c)));
                    return;
                }
                c.Checked = e.NewValue == CheckState.Checked;
                if (c.Kind == CleanKind.ReviewList && !c.Checked) foreach (var i in c.Items) i.Checked = false;
                BeginInvoke(new Action(UpdateTotal));
            };
            list.SelectedIndexChanged += (s, e) => ShowDetail();
            list.DoubleClick += (s, e) => { var c = SelectedCat(); if (c?.Kind == CleanKind.ReviewList) Review(c); };

            var detail = new Card { Dock = DockStyle.Bottom, Height = Dpi.S(130), Margin = new Padding(0, Dpi.S(10), 0, 0) };
            detailTitle = new System.Windows.Forms.Label { Font = Theme.H2, AutoSize = true, Location = new Point(Dpi.S(14), Dpi.S(10)) };
            detailText = new System.Windows.Forms.Label { AutoSize = false, Location = new Point(Dpi.S(14), Dpi.S(36)), Height = Dpi.S(44), ForeColor = Theme.Muted, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            detailButtons = Theme.Row(); detailButtons.Location = new Point(Dpi.S(14), Dpi.S(86));
            detail.Controls.AddRange(new Control[] { detailTitle, detailText, detailButtons });
            detail.Resize += (s, e) => detailText.Width = detail.Width - Dpi.S(28);

            var links = new Panel { Dock = DockStyle.Bottom, Height = Dpi.S(40) };
            var lrow = Theme.Row(); lrow.Location = new Point(0, Dpi.S(8));
            lrow.Controls.Add(Theme.Lbl("More ways to free space:", null, Theme.Muted));
            var l1 = new LinkLabel { Text = "Large files", AutoSize = true, LinkColor = Theme.Accent, Margin = new Padding(Dpi.S(8), 0, 0, 0) }; l1.Click += (s, e) => Main.Navigate("large");
            var l2 = new LinkLabel { Text = "Duplicates", AutoSize = true, LinkColor = Theme.Accent, Margin = new Padding(Dpi.S(12), 0, 0, 0) }; l2.Click += (s, e) => Main.Navigate("dupes");
            var l3 = new LinkLabel { Text = "Apps you don't use", AutoSize = true, LinkColor = Theme.Accent, Margin = new Padding(Dpi.S(12), 0, 0, 0) }; l3.Click += (s, e) => Main.Navigate("apps");
            var l4 = new LinkLabel { Text = "De-bloat Windows", AutoSize = true, LinkColor = Theme.Accent, Margin = new Padding(Dpi.S(12), 0, 0, 0) }; l4.Click += (s, e) => Main.Navigate("debloat");
            lrow.Controls.AddRange(new Control[] { l1, l2, l3, l4 });
            links.Controls.Add(lrow);

            var listCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(Dpi.S(2)) };
            listCard.Controls.Add(list);
            Controls.Add(listCard);
            Controls.Add(links);
            Controls.Add(detail);
            Controls.Add(header);
        }

        public override void OnShow(object arg) { if (!measured && !busy) Measure(); }

        void Measure()
        {
            if (busy) return;
            busy = true;
            measured = true;
            totalLabel.Text = "Measuring... this takes a few seconds.";
            cleanBtn.Enabled = measureBtn.Enabled = false;
            var keepChecked = cats?.ToDictionary(c => c.Id, c => c.Checked);
            Task.Run(() =>
            {
                var list2 = Cleanup.Build();
                foreach (var c in list2)
                {
                    try { c.Measure?.Invoke(c); } catch (Exception ex) { Util.Log("measure " + c.Id + ": " + ex.Message); }
                    bool k;
                    if (keepChecked != null && keepChecked.TryGetValue(c.Id, out k) && c.Kind == CleanKind.Auto) c.Checked = k;
                    BeginInvoke(new Action(() => totalLabel.Text = "Measuring: " + c.Name + "..."));
                }
                return list2;
            }).ContinueWith(t => BeginInvoke(new Action(() =>
            {
                busy = false;
                cleanBtn.Enabled = measureBtn.Enabled = true;
                if (t.IsFaulted) { totalLabel.Text = "Couldn't measure: " + t.Exception?.InnerException?.Message; return; }
                cats = t.Result;
                Fill();
            })));
        }

        void Fill()
        {
            busy = true;
            list.BeginUpdate();
            list.Items.Clear();
            list.Groups.Clear();
            var gSafe = new ListViewGroup("Safe to clean — recreated automatically");
            var gReview = new ListViewGroup("Review — you choose what goes");
            var gSys = new ListViewGroup("System — use the proper setting, never delete by hand");
            list.Groups.AddRange(new[] { gSafe, gReview, gSys });
            foreach (var c in cats)
            {
                string detail = c.Kind == CleanKind.ReviewList
                    ? (c.Count == 0 ? "Nothing found" : c.Count + " found · " + (c.Items.Any(i => i.Checked) ? c.Items.Count(i => i.Checked) + " chosen" : "double-click to choose"))
                    : c.Kind == CleanKind.SystemAction ? (c.Status.Length > 0 ? c.Status : "Select to see options")
                    : (c.Count > 0 ? c.Count.ToString("N0") + " items" : "");
                var it = new ListViewItem(new[] { c.Name, c.Size > 0 ? Util.Size(c.Size) : (c.Kind == CleanKind.SystemAction ? "" : "0 B"), "", detail })
                {
                    Tag = c,
                    Group = c.Label == Core.Label.Safe ? gSafe : c.Label == Core.Label.Review ? gReview : gSys,
                    Checked = c.Kind == CleanKind.Auto ? c.Checked && c.Size > 0 : c.Kind == CleanKind.ReviewList && c.Items.Any(i => i.Checked),
                };
                if (c.Kind == CleanKind.Auto && c.Size == 0) c.Checked = false;
                Theme.SetLabelCell(it, 2, c.Label);
                if (c.Kind == CleanKind.SystemAction) it.ForeColor = Theme.Muted;
                list.Items.Add(it);
            }
            list.EndUpdate();
            busy = false;
            UpdateTotal();
        }

        long SelectedBytes()
        {
            if (cats == null) return 0;
            return cats.Where(c => c.Kind == CleanKind.Auto && c.Checked).Sum(c => c.Size)
                 + cats.Where(c => c.Kind == CleanKind.ReviewList).Sum(c => c.Items.Where(i => i.Checked).Sum(i => i.Size));
        }

        void UpdateTotal()
        {
            if (cats == null) return;
            long possible = cats.Where(c => c.Kind != CleanKind.SystemAction).Sum(c => c.Size);
            totalLabel.Text = "Selected: " + Util.Size(SelectedBytes()) + "   ·   Up to " + Util.Size(possible) + " could be freed in total";
            cleanBtn.Text = "Clean " + Util.Size(SelectedBytes());
        }

        CleanupCategory SelectedCat() => list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as CleanupCategory : null;

        void ShowDetail()
        {
            var c = SelectedCat();
            detailButtons.Controls.Clear();
            if (c == null) { detailTitle.Text = ""; detailText.Text = ""; return; }
            detailTitle.Text = c.Name + (c.Size > 0 ? " · " + Util.Size(c.Size) : "");
            detailText.Text = c.Desc;
            if (c.Kind == CleanKind.ReviewList && c.Count > 0)
            {
                var b = Theme.Button("Choose what to delete...", true);
                b.Click += (s, e) => Review(c);
                detailButtons.Controls.Add(b);
            }
            foreach (var a in c.Actions)
            {
                if (c.Id == "hiber" && (a.Text.Contains("off") ? c.Size == 0 : c.Size > 0)) continue;
                var b = Theme.Button(a.Text);
                var act = a;
                b.Click += (s, e) =>
                {
                    Cursor = Cursors.WaitCursor;
                    try { act.Run(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "Storage manager"); }
                    Cursor = Cursors.Default;
                    if (c.Id == "hiber") { c.Measure(c); Fill(); }
                };
                detailButtons.Controls.Add(b);
            }
        }

        void Review(CleanupCategory c)
        {
            if (c.Items.Count == 0) { MessageBox.Show(this, "Nothing found in this category.", "Storage manager"); return; }
            using (var d = new ReviewDialog(c))
                if (d.ShowDialog(this) == DialogResult.OK) Fill();
        }

        void Clean()
        {
            if (cats == null || busy) return;
            var auto = cats.Where(c => c.Kind == CleanKind.Auto && c.Checked && c.Size > 0).ToList();
            var review = cats.Where(c => c.Kind == CleanKind.ReviewList && c.Items.Any(i => i.Checked)).ToList();
            if (auto.Count == 0 && review.Count == 0) { MessageBox.Show(this, "Tick at least one item first.", "Storage manager"); return; }
            var lines = auto.Select(c => "• " + c.Name + " (" + Util.Size(c.Size) + ")")
                .Concat(review.Select(c => "• " + c.Name + ": " + c.Items.Count(i => i.Checked) + " items (" + Util.Size(c.Items.Where(i => i.Checked).Sum(i => i.Size)) + ")"));
            var msg = "Clean these now?\n\n" + string.Join("\n", lines) +
                      "\n\nTemporary and cache files are deleted permanently. Your own files go to the Recycle Bin." +
                      (review.Any(r => r.Id == "winold") ? "\n\nWindows.old can't be restored after this." : "");
            if (MessageBox.Show(this, msg, "Confirm clean-up", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            busy = true;
            cleanBtn.Enabled = measureBtn.Enabled = false;
            long freed = 0;
            Task.Run(() =>
            {
                foreach (var c in auto.Concat(review))
                {
                    BeginInvoke(new Action(() => totalLabel.Text = "Cleaning: " + c.Name + "..."));
                    try
                    {
                        long f = c.Clean(c);
                        freed += f;
                        if (c.Kind == CleanKind.Auto) ActionLog.Add("Cleanup", "Cleaned " + c.Name, c.Id, f);
                    }
                    catch (Exception ex) { Util.Log("clean " + c.Id + ": " + ex.Message); }
                }
            }).ContinueWith(t => BeginInvoke(new Action(() =>
            {
                busy = false;
                MessageBox.Show(this, "Done. Freed " + Util.Size(freed) + ".\n\nSome files were skipped because programs are using them. That's normal.", "Storage manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Main.RefreshDrives();
                Measure();
            })));
        }
    }

    public class ReviewDialog : Form
    {
        public ReviewDialog(CleanupCategory c)
        {
            Text = c.Name;
            Font = Theme.Font;
            BackColor = Color.White;
            Size = new Size(Dpi.S(860), Dpi.S(540));
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ShowIcon = false;
            Padding = new Padding(Dpi.S(14));
            var intro = new System.Windows.Forms.Label { Text = c.Desc, Dock = DockStyle.Top, Height = Dpi.S(44), ForeColor = Theme.Muted };
            var list = Theme.List(("Name", 300), ("Size", 90), ("Modified", 110), ("Folder", 320));
            list.CheckBoxes = true;
            foreach (var i in c.Items)
            {
                var it = new ListViewItem(new[] { System.IO.Path.GetFileName(i.Path), Util.Size(i.Size), i.Modified == DateTime.MinValue ? "" : i.Modified.ToString("d MMM yyyy"), System.IO.Path.GetDirectoryName(i.Path) ?? "" })
                { Tag = i, Checked = i.Checked, ToolTipText = i.Note };
                list.Items.Add(it);
            }
            list.ShowItemToolTips = true;
            var sum = new System.Windows.Forms.Label { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, Dpi.S(7), Dpi.S(16), 0) };
            Action upd = () => sum.Text = list.CheckedItems.Count + " chosen · " + Util.Size(list.CheckedItems.Cast<ListViewItem>().Sum(x => ((CleanItem)x.Tag).Size));
            list.ItemChecked += (s, e) => upd();
            list.DoubleClick += (s, e) => { if (list.SelectedItems.Count > 0) Util.ShowInExplorer(((CleanItem)list.SelectedItems[0].Tag).Path); };
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Dpi.S(44), FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, Dpi.S(8), 0, 0) };
            var all = Theme.Button("Select all"); all.Click += (s, e) => { foreach (ListViewItem x in list.Items) x.Checked = true; };
            var none = Theme.Button("Select none"); none.Click += (s, e) => { foreach (ListViewItem x in list.Items) x.Checked = false; };
            var ok = Theme.Button("Done", true);
            ok.Click += (s, e) =>
            {
                foreach (ListViewItem x in list.Items) ((CleanItem)x.Tag).Checked = x.Checked;
                c.Checked = c.Items.Any(i => i.Checked);
                DialogResult = DialogResult.OK;
            };
            var cancel = Theme.Button("Cancel"); cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
            bottom.Controls.AddRange(new Control[] { sum, all, none, ok, cancel });
            var hint = new System.Windows.Forms.Label { Text = "Double-click a row to see it in File Explorer.", Dock = DockStyle.Bottom, Height = Dpi.S(22), ForeColor = Theme.Muted, Font = Theme.Small };
            Controls.Add(list);
            Controls.Add(hint);
            Controls.Add(bottom);
            Controls.Add(intro);
            upd();
        }
    }
}
