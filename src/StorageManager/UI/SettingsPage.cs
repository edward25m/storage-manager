using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using StorageManager.Core;

namespace StorageManager.UI
{
    public class SettingsPage : StackPage
    {
        public override void OnShow(object arg) { Render(); }

        void Render()
        {
            Body.SuspendLayout();
            Clear();
            Add(new System.Windows.Forms.Label { Text = "Settings", Font = Theme.H1, AutoSize = false, Height = Dpi.S(40) });

            // never touch
            var c1 = Add(NewCard(270));
            Place(c1, "Never-touch folders", Theme.H2, Theme.Text, Dpi.S(14), Dpi.S(10));
            Place(c1, "Nothing inside these folders is ever suggested for deletion. You can also right-click a folder in File Explorer > Storage manager > Add to never-touch list.", Theme.Font, Theme.Muted, Dpi.S(14), Dpi.S(36), InnerWidth - Dpi.S(40));
            var lb = new ListBox { Location = new Point(Dpi.S(14), Dpi.S(82)), Width = InnerWidth - Dpi.S(28), Height = Dpi.S(126), BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
            foreach (var p in Settings.NeverTouch) lb.Items.Add(p);
            c1.Controls.Add(lb);
            var add = Theme.Button("Add folder...", true); 
            add.Click += (s, e) =>
            {
                using (var d = new FolderBrowserDialog { Description = "Choose a folder Storage manager should never touch" })
                    if (d.ShowDialog(this) == DialogResult.OK) { Settings.AddNeverTouch(d.SelectedPath); Render(); }
            };
            var rem = Theme.Button("Remove"); 
            rem.Click += (s, e) => { if (lb.SelectedItem != null) { Settings.RemoveNeverTouch((string)lb.SelectedItem); Render(); } };
            var lrow = Theme.Row(); lrow.Location = new Point(Dpi.S(14), Dpi.S(218)); lrow.Controls.Add(add); lrow.Controls.Add(rem); c1.Controls.Add(lrow);

            // warnings
            var c2 = Add(NewCard(128));
            Place(c2, "Low-space warnings", Theme.H2, Theme.Text, Dpi.S(14), Dpi.S(10));
            var warn = new CheckBox { Text = "Warn me when any of the laptop's own drives drops below 10% free", AutoSize = true, Location = new Point(Dpi.S(14), Dpi.S(40)), Checked = Settings.GetBool("warnings", true) };
            warn.CheckedChanged += (s, e) => { Cursor = Cursors.WaitCursor; Integration.EnableTray(warn.Checked); Cursor = Cursors.Default; };
            c2.Controls.Add(warn);
            Place(c2, "A small icon in the system tray checks every 15 minutes, and checks disk health once a day. It starts when you sign in. External drives don't trigger warnings.", Theme.Font, Theme.Muted, Dpi.S(14), Dpi.S(68), InnerWidth - Dpi.S(40));

            // integration
            var c3 = Add(NewCard(150));
            Place(c3, "Installation", Theme.H2, Theme.Text, Dpi.S(14), Dpi.S(10));
            Place(c3, Integration.IsInstalled ? "Installed in " + Integration.InstallDir + ". It's in the Start menu and in Settings > Apps." : "Not installed. You're running it straight from the downloaded file.", Theme.Font, Theme.Muted, Dpi.S(14), Dpi.S(38), InnerWidth - Dpi.S(40));
            var menu = new CheckBox { Text = "Show \"Storage manager\" when I right-click a folder or drive", AutoSize = true, Location = new Point(Dpi.S(14), Dpi.S(66)), Checked = Integration.ContextMenuRegistered };
            menu.CheckedChanged += (s, e) => { if (menu.Checked) Integration.RegisterContextMenu(Integration.IsInstalled ? Integration.InstalledExe : Util.ExePath); else Integration.UnregisterContextMenu(); };
            c3.Controls.Add(menu);
            Place(c3, "On Windows 11 it's under \"Show more options\" (or press Shift while right-clicking).", Theme.Small, Theme.Muted, Dpi.S(32), Dpi.S(90));
            var row = Theme.Row(); row.Location = new Point(Dpi.S(14), Dpi.S(112));
            if (!Integration.IsInstalled || !Integration.RunningFromInstall)
            {
                var inst = Theme.Button(Integration.IsInstalled ? "Update installed copy with this one" : "Install on this PC", true);
                inst.Click += (s, e) =>
                {
                    Cursor = Cursors.WaitCursor;
                    try { Integration.Install(); MessageBox.Show(this, "Installed. You'll find Storage manager in the Start menu.", "Storage manager"); }
                    catch (Exception ex) { MessageBox.Show(this, "Couldn't install: " + ex.Message, "Storage manager"); }
                    Cursor = Cursors.Default;
                    Render();
                };
                row.Controls.Add(inst);
            }
            if (Integration.IsInstalled)
            {
                var un = Theme.Button("Uninstall");
                un.Click += (s, e) =>
                {
                    if (MessageBox.Show(this, "Remove Storage manager from this PC? Your files aren't affected.", "Storage manager", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                    Integration.Uninstall();
                    MessageBox.Show(this, "Removed. This window will close.", "Storage manager");
                    Main.Close();
                };
                row.Controls.Add(un);
            }
            c3.Controls.Add(row);
            c3.Height = Dpi.S(156);

            // about
            var c4 = Add(NewCard(120));
            Place(c4, "About", Theme.H2, Theme.Text, Dpi.S(14), Dpi.S(10));
            Place(c4, "Storage manager " + Integration.VersionText + ". Works fully offline. Your data never leaves this PC.", Theme.Font, Theme.Muted, Dpi.S(14), Dpi.S(38));
            var r2 = Theme.Row(); r2.Location = new Point(Dpi.S(14), Dpi.S(70));
            var upd = Theme.Button("Check for updates");
            upd.Click += (s, e) =>
            {
                upd.Enabled = false; upd.Text = "Checking...";
                Task.Run(() => Integration.CheckForUpdate()).ContinueWith(t => BeginInvoke(new Action(() =>
                {
                    upd.Enabled = true; upd.Text = "Check for updates";
                    if (t.Result != null)
                    {
                        if (MessageBox.Show(this, "Version " + t.Result.Version + " is available (you have " + Integration.VersionText + ").\n\nUpdate now? It downloads and installs by itself, then restarts. Your settings and history are kept.", "Storage manager", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                            Main.RunUpdate(t.Result);
                    }
                    else MessageBox.Show(this, "You have the latest version (or the check couldn't reach GitHub).", "Storage manager");
                })));
            };
            var site = Theme.Button("Open GitHub page"); site.Click += (s, e) => Util.Open(Integration.RepoUrl);
            var data = Theme.Button("Open data folder"); data.Click += (s, e) => Util.ShowInExplorer(Util.DataDir);
            r2.Controls.AddRange(new Control[] { upd, site, data });
            c4.Controls.Add(r2);

            Body.ResumeLayout();
            FitWidths();
        }
    }
}
