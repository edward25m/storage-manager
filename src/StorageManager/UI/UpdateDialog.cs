using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Net;
using System.Windows.Forms;
using StorageManager.Core;

namespace StorageManager.UI
{
    /// <summary>Downloads the new version with a progress bar, then swaps it in and restarts the app.</summary>
    public class UpdateDialog : Form
    {
        readonly ProgressBar bar;
        readonly System.Windows.Forms.Label text;
        readonly Button cancel;
        WebClient wc;

        public UpdateDialog(Integration.UpdateInfo info)
        {
            Text = "Updating Storage manager";
            Font = Theme.Font;
            BackColor = Color.White;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = Dpi.Sz(440, 150);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            text = new System.Windows.Forms.Label { Text = "Downloading version " + info.Version + (info.Size > 0 ? " (" + Util.Size(info.Size) + ")" : "") + "...", Location = Dpi.P(18, 18), AutoSize = true };
            bar = new ProgressBar { Location = Dpi.P(18, 52), Size = Dpi.Sz(404, 18), Maximum = 100 };
            cancel = Theme.Button("Cancel");
            cancel.Location = Dpi.P(18, 94);
            cancel.Click += (s, e) => { try { wc?.CancelAsync(); } catch { } DialogResult = DialogResult.Cancel; };
            Controls.AddRange(new Control[] { text, bar, cancel });
            Shown += (s, e) => Start(info);
        }

        void Start(Integration.UpdateInfo info)
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                Directory.CreateDirectory(Path.GetDirectoryName(Integration.DownloadPath));
                if (File.Exists(Integration.DownloadPath)) File.Delete(Integration.DownloadPath);
                wc = new WebClient();
                wc.Headers.Add("User-Agent", "StorageManager");
                wc.DownloadProgressChanged += (s, e) => { bar.Value = Math.Max(0, Math.Min(100, e.ProgressPercentage)); };
                wc.DownloadFileCompleted += Done;
                wc.DownloadFileAsync(new Uri(info.Url), Integration.DownloadPath);
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

        void Done(object sender, AsyncCompletedEventArgs e)
        {
            if (e.Cancelled) return;
            if (e.Error != null) { Fail(e.Error.Message); return; }
            if (!Integration.IsValidDownload(Integration.DownloadPath)) { Fail("The downloaded file looks incomplete."); return; }
            text.Text = "Installing...";
            bar.Value = 100;
            Refresh();
            try
            {
                Integration.ApplyUpdate(Integration.DownloadPath);
                DialogResult = DialogResult.OK;
                Application.Exit();
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

        void Fail(string why)
        {
            Util.Log("update failed: " + why);
            MessageBox.Show(this, "The update didn't work: " + why + "\n\nCheck your internet connection and try again. Nothing was changed.", "Storage manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            DialogResult = DialogResult.Abort;
        }
    }
}
