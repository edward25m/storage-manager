using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using StorageManager.Core;

namespace StorageManager.UI
{
    public class DebloatPage : Page
    {
        readonly ListView list;
        readonly System.Windows.Forms.Label status, banner;
        readonly Button applyBtn, lightBtn, thoroughBtn, customBtn, applyTop;
        readonly Panel bannerPanel;
        List<DebloatItem> items;
        List<(string name, string appx)> cameBack;
        bool loading, filling;

        public DebloatPage()
        {
            var header = new Panel { Dock = DockStyle.Top, Height = Dpi.S(118) };
            header.Controls.Add(new System.Windows.Forms.Label { Text = "De-bloat Windows", Font = Theme.H1, AutoSize = true, Location = new Point(0, 0) });
            header.Controls.Add(new System.Windows.Forms.Label { Text = "Step 1: pick a level, or tick items yourself.   Step 2: click Apply.   Step 3: restart the laptop when it says done.\nA restore point is made first, and every change can be undone from History.", AutoSize = true, Location = new Point(Dpi.S(2), Dpi.S(38)), ForeColor = Theme.Muted });
            var row = Theme.Row(); row.Location = new Point(0, Dpi.S(80));
            row.Controls.Add(new System.Windows.Forms.Label { Text = "Level:", AutoSize = true, Margin = new Padding(0, Dpi.S(5), Dpi.S(8), 0) });
            lightBtn = Theme.Button("Light"); lightBtn.Click += (s, e) => Preset(DebloatLevel.Light);
            thoroughBtn = Theme.Button("Thorough"); thoroughBtn.Click += (s, e) => Preset(DebloatLevel.Thorough);
            customBtn = Theme.Button("Custom (untick all)"); customBtn.Click += (s, e) => Preset(DebloatLevel.Manual);
            applyTop = Theme.Button("Apply ticked changes", true);
            applyTop.Margin = new Padding(Dpi.S(24), 0, 0, 0);
            applyTop.Click += (s, e) => Apply();
            row.Controls.AddRange(new Control[] { lightBtn, thoroughBtn, customBtn, applyTop });
            header.Controls.Add(row);

            bannerPanel = new Panel { Dock = DockStyle.Top, Height = 0, BackColor = Theme.ReviewBg, Padding = new Padding(Dpi.S(10), Dpi.S(8), Dpi.S(10), Dpi.S(8)), Visible = false };
            banner = new System.Windows.Forms.Label { Dock = DockStyle.Fill, ForeColor = Theme.ReviewFg };
            var again = Theme.Button("Remove them again"); again.Dock = DockStyle.Right; again.Click += (s, e) => RemoveAgain();
            bannerPanel.Controls.Add(banner); bannerPanel.Controls.Add(again);

            list = Theme.List(("Item", 330), ("Status", 150), ("Details", 520));
            list.CheckBoxes = true;
            list.ShowGroups = true;
            list.ShowItemToolTips = true;
            list.ItemCheck += (s, e) =>
            {
                if (filling) return;
                var it = list.Items[e.Index].Tag as DebloatItem;
                if (it == null) return;
                if (it.Protected || it.Applied) { e.NewValue = CheckState.Unchecked; return; }
                it.Checked = e.NewValue == CheckState.Checked;
                BeginInvoke(new Action(UpdateStatus));
            };

            var bottom = Theme.Row(); bottom.Dock = DockStyle.Bottom; bottom.AutoSize = false; bottom.Height = Dpi.S(46); bottom.Padding = new Padding(0, Dpi.S(10), 0, 0);
            applyBtn = Theme.Button("Apply ticked changes", true); applyBtn.Click += (s, e) => Apply();
            var refresh = Theme.Button("Refresh"); refresh.Click += (s, e) => Load();
            status = new System.Windows.Forms.Label { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(Dpi.S(8), Dpi.S(7), 0, 0) };
            bottom.Controls.AddRange(new Control[] { applyBtn, refresh, status });

            var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(Dpi.S(2)) };
            card.Controls.Add(list);
            Controls.Add(card);
            Controls.Add(bottom);
            Controls.Add(bannerPanel);
            Controls.Add(header);
        }

        public override void OnShow(object arg) { if (items == null) Load(); }

        new void Load()
        {
            if (loading) return;
            loading = true;
            status.Text = "Checking what's installed... (takes a few seconds)";
            applyBtn.Enabled = applyTop.Enabled = false;
            Task.Run(() => { var i = Debloat.Build(); var c = Debloat.CameBack(); return (i, c); }).ContinueWith(t => BeginInvoke(new Action(() =>
            {
                loading = false;
                applyBtn.Enabled = applyTop.Enabled = true;
                if (t.IsFaulted) { status.Text = "Couldn't read the list: " + t.Exception?.InnerException?.Message; return; }
                items = t.Result.i;
                cameBack = t.Result.c;
                bannerPanel.Visible = cameBack.Count > 0;
                bannerPanel.Height = cameBack.Count > 0 ? Dpi.S(50) : 0;
                banner.Text = cameBack.Count + " app(s) you removed came back, probably after a Windows update: " + string.Join(", ", cameBack.Select(x => x.name));
                Fill();
            })));
        }

        static readonly string[] GroupOrder = { "Preinstalled apps", "Xbox apps", "Manufacturer apps", "Startup programs", "Ads and suggestions", "Background extras", "Background services", "Always kept" };

        void Fill()
        {
            filling = true;
            list.BeginUpdate();
            list.Items.Clear();
            list.Groups.Clear();
            foreach (var gname in GroupOrder)
            {
                var g = items.Where(i => i.Group == gname).ToList();
                if (g.Count == 0) continue;
                string title = gname;
                if (gname == "Manufacturer apps") title += " — never ticked automatically, some control battery or keys";
                if (gname == "Startup programs") title += " — turning off only stops auto-start, nothing is removed";
                if (gname == "Always kept") title += " — needed by Windows";
                var lg = new ListViewGroup(title);
                list.Groups.Add(lg);
                foreach (var it in g.OrderBy(x => x.Applied).ThenBy(x => x.Level).ThenBy(x => x.Name))
                {
                    var lv = new ListViewItem(new[] { it.Name, it.Status, it.Desc }) { Tag = it, Group = lg, Checked = it.Checked && !it.Applied && !it.Protected, ToolTipText = it.Desc };
                    if (it.Protected || it.Applied) lv.ForeColor = Theme.Muted;
                    list.Items.Add(lv);
                }
            }
            list.EndUpdate();
            filling = false;
            UpdateStatus();
        }

        void Preset(DebloatLevel level)
        {
            if (items == null) return;
            foreach (var it in items)
            {
                if (it.Protected || it.Applied) { it.Checked = false; continue; }
                it.Checked = level != DebloatLevel.Manual && (it.Level == DebloatLevel.Light || level == DebloatLevel.Thorough && it.Level == DebloatLevel.Thorough);
            }
            foreach (var b in new[] { lightBtn, thoroughBtn, customBtn }) { b.BackColor = Color.White; b.ForeColor = Theme.Text; }
            var sel = level == DebloatLevel.Light ? lightBtn : level == DebloatLevel.Thorough ? thoroughBtn : customBtn;
            sel.BackColor = Theme.AccentLight; sel.ForeColor = Theme.Accent;
            Fill();
        }

        void UpdateStatus()
        {
            if (items == null) return;
            int n = items.Count(i => i.Checked);
            status.Text = n == 0 ? "Nothing ticked yet. Pick a level above or tick items." : n + " changes ticked. Click Apply to make them.";
            applyBtn.Text = applyTop.Text = n == 0 ? "Apply ticked changes" : "Apply " + n + " changes";
        }

        void Apply()
        {
            var chosen = items?.Where(i => i.Checked && !i.Protected && !i.Applied).ToList();
            if (chosen == null || chosen.Count == 0) { MessageBox.Show(this, "Tick at least one item, or pick a level above.", "Storage manager"); return; }
            var summary = string.Join("\n", chosen.GroupBy(c => c.Group).Select(g => "• " + g.Key + ": " + string.Join(", ", g.Select(x => x.Name).Take(8)) + (g.Count() > 8 ? " and " + (g.Count() - 8) + " more" : "")));
            var win32 = chosen.Count(c => c.Kind == DebloatKind.Win32);
            var msg = "These changes will be made:\n\n" + summary + "\n\nA System Restore point is created first. Removed Store apps can be reinstalled from History." +
                      (win32 > 0 ? "\n\n" + win32 + " manufacturer program(s) will open their own uninstaller." : "") +
                      "\n\nSome changes show after you sign out or restart.";
            if (MessageBox.Show(this, msg, "Confirm changes", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;

            applyBtn.Enabled = applyTop.Enabled = false;
            status.Text = "Creating a restore point...";
            Task.Run(() => Debloat.CreateRestorePoint("Before Storage manager de-bloat")).ContinueWith(rp => BeginInvoke(new Action(() =>
            {
                if (!rp.Result)
                {
                    var r = MessageBox.Show(this, "A restore point couldn't be created (System Restore may be turned off for this drive).\n\nYou can still undo each change from History. Continue anyway?", "Storage manager", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (r != DialogResult.Yes) { applyBtn.Enabled = applyTop.Enabled = true; status.Text = "Cancelled."; return; }
                }
                Task.Run(() => Debloat.Apply(chosen, s => BeginInvoke(new Action(() => status.Text = s)))).ContinueWith(t => BeginInvoke(new Action(() =>
                {
                    applyBtn.Enabled = applyTop.Enabled = true;
                    var failed = t.IsFaulted ? new List<string> { t.Exception?.InnerException?.Message } : t.Result;
                    MessageBox.Show(this, failed.Count == 0 ? "All done. Restart the laptop to finish." : "Done, except: " + string.Join(", ", failed) + ".", "Storage manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    items = null;
                    Load();
                })));
            })));
        }

        void RemoveAgain()
        {
            if (cameBack == null || cameBack.Count == 0) return;
            status.Text = "Removing again...";
            var names = cameBack.Select(c => c.appx).ToList();
            Task.Run(() => Debloat.ReRemove(names)).ContinueWith(t => BeginInvoke(new Action(() => { items = null; Load(); })));
        }
    }
}
