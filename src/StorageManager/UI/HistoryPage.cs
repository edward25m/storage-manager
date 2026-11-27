using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using StorageManager.Core;

namespace StorageManager.UI
{
    public class HistoryPage : Page
    {
        readonly ListView actions, growth;
        readonly ComboBox compareBox;
        readonly System.Windows.Forms.Label growthInfo;
        List<ActionEntry> entries;
        List<string> scanFiles;

        public HistoryPage()
        {
            var header = new Panel { Dock = DockStyle.Top, Height = Dpi.S(44) };
            header.Controls.Add(new System.Windows.Forms.Label { Text = "History", Font = Theme.H1, AutoSize = true, Location = new Point(0, 0) });

            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, BackColor = Theme.Bg, SplitterWidth = Dpi.S(12) };

            // actions
            var top = split.Panel1;
            var t1 = new System.Windows.Forms.Label { Text = "What you deleted or changed", Font = Theme.H2, Dock = DockStyle.Top, Height = Dpi.S(28) };
            actions = Theme.List(("When", 130), ("What", 460), ("Size", 90), ("Can undo", 260));
            actions.MultiSelect = false;
            var aBtns = Theme.Row(); aBtns.Dock = DockStyle.Bottom; aBtns.AutoSize = false; aBtns.Height = Dpi.S(44); aBtns.Padding = new Padding(0, Dpi.S(8), 0, 0);
            var undo = Theme.Button("Undo selected"); undo.Click += (s, e) => Undo();
            var bin = Theme.Button("Open Recycle Bin"); bin.Click += (s, e) => Util.Open("shell:RecycleBinFolder");
            aBtns.Controls.Add(undo); aBtns.Controls.Add(bin);
            aBtns.Controls.Add(new System.Windows.Forms.Label { Text = "Deleted files are restored from the Recycle Bin: right-click a file there and choose Restore.", AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(Dpi.S(8), Dpi.S(7), 0, 0) });
            var c1 = new Card { Dock = DockStyle.Fill, Padding = new Padding(Dpi.S(2)) }; c1.Controls.Add(actions);
            top.Controls.Add(c1); top.Controls.Add(aBtns); top.Controls.Add(t1);

            // growth
            var bot = split.Panel2;
            var t2 = new System.Windows.Forms.Label { Text = "What grew between scans", Font = Theme.H2, Dock = DockStyle.Top, Height = Dpi.S(28) };
            var gRow = Theme.Row(); gRow.Dock = DockStyle.Top; gRow.AutoSize = false; gRow.Height = Dpi.S(36);
            gRow.Controls.Add(new System.Windows.Forms.Label { Text = "Compare the latest scan with:", AutoSize = true, Margin = new Padding(0, Dpi.S(5), Dpi.S(8), 0) });
            compareBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = Dpi.S(300) };
            compareBox.SelectedIndexChanged += (s, e) => FillGrowth();
            gRow.Controls.Add(compareBox);
            growthInfo = new System.Windows.Forms.Label { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(Dpi.S(12), Dpi.S(5), 0, 0) };
            gRow.Controls.Add(growthInfo);
            growth = Theme.List(("Change", 110), ("Before", 100), ("Now", 100), ("Folder", 600));
            growth.DoubleClick += (s, e) => { if (growth.SelectedItems.Count > 0) Main.Navigate("explore", (string)growth.SelectedItems[0].Tag); };
            var c2 = new Card { Dock = DockStyle.Fill, Padding = new Padding(Dpi.S(2)) }; c2.Controls.Add(growth);
            bot.Controls.Add(c2); bot.Controls.Add(gRow); bot.Controls.Add(t2);

            Controls.Add(split);
            Controls.Add(header);
            bool sized = false;
            Resize += (s, e) =>
            {
                if (sized || Height < Dpi.S(400)) return;
                sized = true;
                try { split.SplitterDistance = (int)(split.Height * 0.5); } catch { sized = false; }
            };
        }

        public override void OnShow(object arg) { FillActions(); FillScans(); }
        public override void OnScanChanged() { FillScans(); }

        void FillActions()
        {
            entries = ActionLog.All();
            actions.BeginUpdate();
            actions.Items.Clear();
            for (int i = entries.Count - 1; i >= 0 && actions.Items.Count < 1000; i--)
            {
                var e = entries[i];
                string can = e.Undone ? "Undone" : !string.IsNullOrEmpty(e.Undo) ? (e.Undo.StartsWith("appx|") ? "Yes, reinstall from Store" : "Yes") : e.Kind == "Recycle" ? "From the Recycle Bin" : "No";
                var it = new ListViewItem(new[] { e.When.ToString("d MMM, HH:mm"), e.What, e.Size > 0 ? Util.Size(e.Size) : "", can }) { Tag = i };
                if (e.Undone) it.ForeColor = Theme.Muted;
                actions.Items.Add(it);
            }
            actions.EndUpdate();
        }

        void Undo()
        {
            if (actions.SelectedItems.Count == 0) { MessageBox.Show(this, "Select a change first.", "Storage manager"); return; }
            var idx = (int)actions.SelectedItems[0].Tag;
            var e = entries[idx];
            if (e.Undone) { MessageBox.Show(this, "This was already undone.", "Storage manager"); return; }
            if (e.Kind == "Recycle") { Util.Open("shell:RecycleBinFolder"); return; }
            if (string.IsNullOrEmpty(e.Undo)) { MessageBox.Show(this, "This change can't be undone automatically.", "Storage manager"); return; }
            Cursor = Cursors.WaitCursor;
            var msg = Debloat.Undo(e.Undo);
            Cursor = Cursors.Default;
            if (!msg.StartsWith("Couldn't") && !e.Undo.StartsWith("appx|"))
            {
                e.Undone = true;
                ActionLog.Save(entries);
            }
            if (e.Undo.StartsWith("appx|")) { e.Undone = true; ActionLog.Save(entries); }
            MessageBox.Show(this, msg, "Storage manager");
            FillActions();
        }

        void FillScans()
        {
            var drive = Main.CurrentKey != null ? Path.GetPathRoot(Main.CurrentKey) : Util.SystemDrive;
            scanFiles = ScanHistory.Files(drive);
            compareBox.Items.Clear();
            growth.Items.Clear();
            if (scanFiles.Count < 2)
            {
                growthInfo.Text = "Scan " + drive.TrimEnd('\\') + " on two different days to see what changed. You have " + scanFiles.Count + " scan(s) so far.";
                return;
            }
            for (int i = scanFiles.Count - 2; i >= 0; i--)
            {
                var when = DateTime.ParseExact(Path.GetFileNameWithoutExtension(scanFiles[i]), "yyyyMMdd-HHmmss", null);
                compareBox.Items.Add(new ComboItem { Text = when.ToString("ddd d MMM yyyy, HH:mm") + " (" + Util.Ago(when) + ")", Value = scanFiles[i] });
            }
            compareBox.SelectedIndex = 0;
        }

        class ComboItem { public string Text, Value; public override string ToString() => Text; }

        void FillGrowth()
        {
            growth.BeginUpdate();
            growth.Items.Clear();
            try
            {
                var older = ScanHistory.Load(((ComboItem)compareBox.SelectedItem).Value);
                var newer = ScanHistory.Load(scanFiles.Last());
                var delta = newer.Total - older.Total;
                growthInfo.Text = "Total: " + (delta >= 0 ? "+" : "−") + Util.Size(Math.Abs(delta)) + ". Double-click a folder to open it.";
                foreach (var g in ScanHistory.Compare(older, newer))
                {
                    var it = new ListViewItem(new[] { (g.Delta >= 0 ? "+" : "−") + Util.Size(Math.Abs(g.Delta)), Util.Size(g.Before), Util.Size(g.After), g.Path }) { Tag = g.Path };
                    it.ForeColor = g.Delta >= 0 ? Theme.Text : Theme.Muted;
                    growth.Items.Add(it);
                }
            }
            catch (Exception ex) { growthInfo.Text = "Couldn't compare: " + ex.Message; }
            growth.EndUpdate();
        }
    }
}
