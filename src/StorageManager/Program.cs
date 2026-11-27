using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using StorageManager.Core;
using StorageManager.UI;

namespace StorageManager
{
    static class Program
    {
        public const string MainMutex = "Global\\StorageManagerMain";
        public const string SignalName = "Global\\StorageManagerMainSignal";
        public static string PendingFile => Path.Combine(Util.DataDir, "pending.txt");

        [STAThread]
        static void Main(string[] args)
        {
            Dpi.InitFromSystem();
            Theme.Init();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => { Util.Log("UI error: " + e.Exception); MessageBox.Show("Something went wrong: " + e.Exception.Message, "Storage manager", MessageBoxButtons.OK, MessageBoxIcon.Warning); };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Util.Log("Fatal: " + e.ExceptionObject);

            var cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            var arg = args.Length > 1 ? args[1] : "";

            if (cmd != "--after-update") Integration.CleanupOldFiles();

            if (cmd == "--tray")
            {
                bool created;
                using (var m = new Mutex(true, "Global\\StorageManagerTray", out created))
                {
                    if (!created) return;
                    Application.Run(new TrayApp());
                }
                return;
            }
            if (cmd == "--uninstall")
            {
                if (MessageBox.Show("Remove Storage manager from this PC?\n\nYour files aren't affected. The right-click menu and low-space warnings will be removed too.", "Storage manager", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    Integration.Uninstall();
                    MessageBox.Show("Storage manager was removed.", "Storage manager");
                }
                return;
            }
            if (cmd == "--protect")
            {
                if (arg.Length > 0)
                {
                    Settings.AddNeverTouch(arg);
                    MessageBox.Show("\"" + arg + "\" is now on your never-touch list. Storage manager won't suggest deleting anything inside it.", "Storage manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return;
            }

            bool isNew;
            using (var mutex = new Mutex(true, MainMutex, out isNew))
            {
                if (!isNew && cmd == "--after-update")
                {
                    // the old version is still closing; wait for it
                    try { isNew = mutex.WaitOne(TimeSpan.FromSeconds(20)); }
                    catch (AbandonedMutexException) { isNew = true; }
                }
                if (cmd == "--after-update") Integration.AfterUpdate();
                if (!isNew)
                {
                    // forward the request to the window that's already open
                    try
                    {
                        File.WriteAllText(PendingFile, (cmd.Length > 0 ? cmd : "--show") + "\t" + arg);
                        using (var ev = EventWaitHandle.OpenExisting(SignalName)) ev.Set();
                    }
                    catch { }
                    return;
                }
                using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName))
                {
                    var form = new MainForm(signal);
                    form.StartupCommand = cmd;
                    form.StartupArg = arg;
                    Application.Run(form);
                }
            }
        }
    }
}
