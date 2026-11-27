using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using StorageManager.Core;

namespace StorageManager.UI
{
    /// <summary>Runs in the system tray. Warns when an internal drive drops below 10% free, and when a drive's health gets worse.</summary>
    public class TrayApp : ApplicationContext
    {
        readonly NotifyIcon icon;
        readonly Timer timer;
        readonly Dictionary<string, DateTime> lastWarned = new Dictionary<string, DateTime>();
        DateTime lastHealth = DateTime.MinValue;
        readonly Control marshal = new Control();
        const double Threshold = 10.0;

        public TrayApp()
        {
            marshal.CreateControl();
            icon = new NotifyIcon
            {
                Icon = Icon.ExtractAssociatedIcon(Util.ExePath),
                Text = "Storage manager",
                Visible = true,
            };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open Storage manager", null, (s, e) => OpenMain(""));
            menu.Items.Add("Check space now", null, (s, e) => Check(true));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Turn off warnings for good", null, (s, e) =>
            {
                if (MessageBox.Show("Stop low-space warnings? You can turn them back on in Storage manager's settings.", "Storage manager", MessageBoxButtons.YesNo) == DialogResult.Yes)
                {
                    Integration.EnableTray(false);
                    ExitThread();
                }
            });
            menu.Items.Add("Exit", null, (s, e) =>
            {
                icon.Visible = false;
                ExitThread();
            });
            icon.ContextMenuStrip = menu;
            icon.DoubleClick += (s, e) => OpenMain("");
            icon.BalloonTipClicked += (s, e) => OpenMain(icon.Tag as string ?? "");

            timer = new Timer { Interval = 15 * 60 * 1000 };
            timer.Tick += (s, e) => Check(false);
            timer.Start();
            var first = new Timer { Interval = 60 * 1000 };
            first.Tick += (s, e) => { first.Stop(); Check(false); };
            first.Start();
        }

        void OpenMain(string tag)
        {
            var args = "";
            if (!string.IsNullOrEmpty(tag))
            {
                var p = tag.Split('\t');
                args = p[0] + (p.Length > 1 && p[1].Length > 0 ? " \"" + p[1].TrimEnd('\\') + "\"" : "");
            }
            try { Process.Start(new ProcessStartInfo(Util.ExePath, args) { UseShellExecute = true }); } catch { }
        }

        void Check(bool manual)
        {
            try
            {
                Drives.Refresh();
                var low = Drives.List().Where(d => !d.External && d.Total > 0 && d.FreePercent < Threshold).ToList();
                foreach (var d in low)
                {
                    DateTime t;
                    if (!manual && lastWarned.TryGetValue(d.Root, out t) && (DateTime.Now - t).TotalHours < 6) continue;
                    lastWarned[d.Root] = DateTime.Now;
                    icon.Tag = "--analyze\t" + d.Root;
                    icon.ShowBalloonTip(15000, "Drive " + d.Root.TrimEnd('\\') + " is almost full",
                        "Only " + d.FreePercent.ToString("0") + "% free (" + Util.Size(d.Free) + "). Click to see what's using the space.", ToolTipIcon.Warning);
                    return;
                }
                if (manual)
                {
                    icon.Tag = "";
                    icon.ShowBalloonTip(5000, "Storage manager", "All drives have more than 10% free.", ToolTipIcon.Info);
                }
                if ((DateTime.Now - lastHealth).TotalHours >= 24)
                {
                    lastHealth = DateTime.Now;
                    Task.Run(() => CheckHealth());
                }
            }
            catch (Exception ex) { Util.Log("tray check: " + ex.Message); }
        }

        void CheckHealth()
        {
            var disks = Health.Read();
            foreach (var d in disks)
            {
                var key = "health-" + d.Model + "#" + d.Number;
                var prev = Settings.Get(key, "Good");
                var now = Health.StateText(d.State);
                Settings.Set(key, now);
                if (d.State == HealthState.Watch && prev == "Good" || d.State == HealthState.ReplaceSoon && prev != "Replace soon")
                {
                    var disk = d;
                    marshal.BeginInvoke(new Action(() =>
                    {
                        icon.Tag = "--health\t" + (disk.Letters.Split(',').FirstOrDefault() ?? "").Trim();
                        icon.ShowBalloonTip(20000, disk.Model + ": " + now, disk.Advice, ToolTipIcon.Warning);
                    }));
                }
            }
        }

        protected override void ExitThreadCore()
        {
            icon.Visible = false;
            icon.Dispose();
            base.ExitThreadCore();
        }
    }
}
