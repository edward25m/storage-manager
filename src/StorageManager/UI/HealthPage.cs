using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using StorageManager.Core;

namespace StorageManager.UI
{
    public class HealthPage : StackPage
    {
        List<DiskHealth> disks;
        DateTime checkedAt;
        bool loading;

        public override void OnShow(object arg)
        {
            if (disks == null || (DateTime.Now - checkedAt).TotalMinutes > 10) Load(); else Render();
        }

        new void Load()
        {
            if (loading) return;
            loading = true;
            Render();
            Task.Run(() => Health.Read()).ContinueWith(t => BeginInvoke(new Action(() =>
            {
                loading = false;
                disks = t.IsFaulted ? new List<DiskHealth>() : t.Result;
                checkedAt = DateTime.Now;
                Render();
            })));
        }

        void Render()
        {
            Body.SuspendLayout();
            Clear();
            var head = Add(new Panel { Height = Dpi.S(64) });
            head.Controls.Add(new System.Windows.Forms.Label { Text = "Disk health", Font = Theme.H1, AutoSize = true, Location = new Point(0, 0) });
            head.Controls.Add(new System.Windows.Forms.Label { Text = loading ? "Checking drives..." : "Checked " + checkedAt.ToString("HH:mm") + ". The tray checks once a day and warns you if a drive gets worse.", AutoSize = true, Location = new Point(Dpi.S(2), Dpi.S(38)), ForeColor = Theme.Muted });
            var again = Theme.Button("Check again"); again.Location = new Point(InnerWidth - Dpi.S(120), Dpi.S(4)); again.Anchor = AnchorStyles.Top | AnchorStyles.Right; again.Click += (s, e) => Load();
            head.Controls.Add(again);

            if (disks != null)
            {
                if (disks.Count == 0) { var c = Add(NewCard(60)); Place(c, "No drive information available.", Theme.Font, Theme.Muted, Dpi.S(14), Dpi.S(20)); }
                foreach (var d in disks) RenderDisk(d);
            }
            Body.ResumeLayout();
            FitWidths();
        }

        void RenderDisk(DiskHealth d)
        {
            var card = Add(NewCard(200));
            Place(card, (d.Letters.Length > 0 ? d.Letters + "  ·  " : "") + d.Model, Theme.H2, Theme.Text, Dpi.S(14), Dpi.S(12));
            Place(card, (d.Media.Length > 0 ? d.Media : "Drive") + " · " + Util.Size(d.Size) + " · " + (d.External ? "external" : "internal") + (d.Bus.Length > 0 ? " · " + d.Bus : ""), Theme.Small, Theme.Muted, Dpi.S(14), Dpi.S(38));

            Color bg, fg;
            switch (d.State)
            {
                case HealthState.Good: bg = Theme.SafeBg; fg = Theme.SafeFg; break;
                case HealthState.Watch: bg = Theme.ReviewBg; fg = Theme.ReviewFg; break;
                case HealthState.ReplaceSoon: bg = Theme.DangerBg; fg = Theme.DangerFg; break;
                default: bg = Theme.SystemBg; fg = Theme.SystemFg; break;
            }
            var badge = new System.Windows.Forms.Label { Text = Health.StateText(d.State), AutoSize = true, BackColor = bg, ForeColor = fg, Padding = new Padding(Dpi.S(10), Dpi.S(3), Dpi.S(10), Dpi.S(3)), Font = Theme.Bold, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            card.Controls.Add(badge);
            badge.Location = new Point(InnerWidth - badge.PreferredWidth - Dpi.S(18), Dpi.S(14));

            var tiles = new FlowLayoutPanel { Location = new Point(Dpi.S(14), Dpi.S(64)), Width = InnerWidth - Dpi.S(28), Height = Dpi.S(74), WrapContents = false, BackColor = Color.Transparent, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
            int tw = Math.Max(Dpi.S(140), (InnerWidth - Dpi.S(28)) / 4 - Dpi.S(10));
            if (d.HealthPercent.HasValue) tiles.Controls.Add(Tile("Health", d.HealthPercent + "%", d.Media == "SSD" ? "of rated life left" : "", tw, d.HealthPercent.Value));
            else tiles.Controls.Add(Tile("Health", Health.StateText(d.State), d.HealthStatus.Length > 0 ? "Windows says: " + d.HealthStatus : "", tw));
            tiles.Controls.Add(Tile("Temperature", d.Temperature.HasValue ? d.Temperature + " °C" : "—", d.Temperature.HasValue ? (d.Temperature > (d.Media == "SSD" ? 70 : 55) ? "Hot" : d.Temperature > (d.Media == "SSD" ? 55 : 45) ? "Warm" : "Normal") : "Not reported", tw));
            tiles.Controls.Add(Tile("Time powered on", d.PowerOnHours.HasValue ? d.PowerOnHours.Value.ToString("N0") + "h" : "—", d.PowerOnHours.HasValue ? About(d.PowerOnHours.Value) : "Not reported", tw));
            if (d.Reallocated.HasValue || d.Pending.HasValue)
                tiles.Controls.Add(Tile("Bad sectors", d.BadSectors.ToString(), d.BadSectorsChange.HasValue && d.BadSectorsChange > 0 ? "Up " + d.BadSectorsChange + " since last month" : d.BadSectors == 0 ? "None" : "Not growing", tw));
            else
                tiles.Controls.Add(Tile("Errors", ((d.ReadErrors ?? 0) + (d.WriteErrors ?? 0)).ToString(), d.ReadErrors.HasValue ? "Uncorrected read/write errors" : "Not reported", tw));
            card.Controls.Add(tiles);

            var advice = Place(card, d.Advice, Theme.Font, d.State == HealthState.Good ? Theme.Muted : fg, Dpi.S(14), Dpi.S(148), InnerWidth - Dpi.S(220));
            int y = Math.Max(Dpi.S(148) + advice.Height + Dpi.S(8), Dpi.S(176));

            var letters = d.Letters.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (letters.Length > 0 && !d.External)
            {
                var opt = Theme.Button(d.Media == "SSD" ? "Optimize (TRIM)" : d.Media == "Hard disk" ? "Optimize (defragment)" : "Optimize");
                opt.Location = new Point(InnerWidth - opt.PreferredSize.Width - Dpi.S(20), Dpi.S(146));
                opt.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                var l = letters[0];
                opt.Click += (s, e) =>
                {
                    Util.RunVisible("defrag " + l + " /O /U /V & echo. & echo Done. You can close this window.", "Optimize " + l);
                    ActionLog.Add("System", "Optimized drive " + l + (d.Media == "SSD" ? " (TRIM)" : " (defragment)"), l, 0);
                };
                card.Controls.Add(opt);
            }
            card.Height = y + Dpi.S(10);
        }

        static string About(int hours)
        {
            // laptops typically run ~8 hours a day
            double days = hours / 24.0;
            if (days < 60) return "About " + (int)days + " days of running";
            if (days < 730) return "About " + (int)(days / 30) + " months of running";
            return "About " + (days / 365).ToString("0.0") + " years of running";
        }

        Control Tile(string title, string value, string sub, int width, int barPercent = -1)
        {
            var p = new Panel { Width = width, Height = Dpi.S(70), Margin = new Padding(0, 0, Dpi.S(10), 0), BackColor = Color.FromArgb(245, 247, 250) };
            p.Paint += (s, e) =>
            {
                TextRenderer.DrawText(e.Graphics, title, Theme.Small, new Point(Dpi.S(10), Dpi.S(6)), Theme.Muted);
                TextRenderer.DrawText(e.Graphics, value, Theme.H2, new Point(Dpi.S(9), Dpi.S(22)), Theme.Text);
                if (barPercent >= 0)
                {
                    using (var b = new SolidBrush(Color.White)) e.Graphics.FillRectangle(b, Dpi.S(10), Dpi.S(52), width - Dpi.S(20), Dpi.S(6));
                    using (var b = new SolidBrush(barPercent >= 30 ? Theme.Accent : Theme.ReviewFg)) e.Graphics.FillRectangle(b, Dpi.S(10), Dpi.S(52), (width - Dpi.S(20)) * barPercent / 100, Dpi.S(6));
                }
                else TextRenderer.DrawText(e.Graphics, sub, Theme.Small, new Rectangle(Dpi.S(10), Dpi.S(48), width - Dpi.S(14), Dpi.S(18)), Theme.Muted, TextFormatFlags.EndEllipsis);
            };
            return p;
        }
    }
}
