using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace StorageManager.Core
{
    /// <summary>Installing into Program Files, Start menu shortcut, Explorer right-click menu, tray task, uninstall entry, updates.</summary>
    public static class Integration
    {
        public const string RepoUrl = "https://github.com/edward25m/storage-manager";
        public const string TaskName = "Storage manager tray";
        public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Storage Manager");
        public static string InstalledExe => Path.Combine(InstallDir, "StorageManager.exe");
        public static bool IsInstalled => File.Exists(InstalledExe);
        public static bool RunningFromInstall => string.Equals(Path.GetFullPath(Util.ExePath), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);
        public static Version Version => Assembly.GetExecutingAssembly().GetName().Version;
        public static string VersionText => Version.Major + "." + Version.Minor + "." + Version.Build;

        static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Storage manager.lnk");

        /// <summary>Copies this exe into Program Files and sets everything up. Returns the installed path.</summary>
        public static string Install()
        {
            Directory.CreateDirectory(InstallDir);
            if (!RunningFromInstall)
            {
                // stop a running tray copy so the file can be replaced
                foreach (var p in Process.GetProcessesByName("StorageManager"))
                    if (p.Id != Process.GetCurrentProcess().Id) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
                File.Copy(Util.ExePath, InstalledExe, true);
            }
            CreateShortcut(StartMenuLink, InstalledExe);
            RegisterContextMenu(InstalledExe);
            RegisterUninstall();
            if (Settings.GetBool("warnings", true)) EnableTray(true);
            return InstalledExe;
        }

        public static void Uninstall()
        {
            EnableTray(false);
            UnregisterContextMenu();
            try { File.Delete(StartMenuLink); } catch { }
            try { Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\StorageManager", false); } catch { }
            // remove the program folder after this process exits
            Process.Start(new ProcessStartInfo("cmd.exe", "/c timeout /t 3 /nobreak >nul & rd /s /q \"" + InstallDir + "\"") { CreateNoWindow = true, UseShellExecute = false });
        }

        static void CreateShortcut(string link, string target)
        {
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell");
                dynamic shell = Activator.CreateInstance(t);
                dynamic sc = shell.CreateShortcut(link);
                sc.TargetPath = target;
                sc.WorkingDirectory = Path.GetDirectoryName(target);
                sc.Description = "See where your storage goes and clean it up";
                sc.IconLocation = target + ",0";
                sc.Save();
            }
            catch (Exception ex) { Util.Log("shortcut: " + ex.Message); }
        }

        static void RegisterUninstall()
        {
            try
            {
                using (var k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\StorageManager"))
                {
                    k.SetValue("DisplayName", "Storage manager");
                    k.SetValue("DisplayVersion", VersionText);
                    k.SetValue("Publisher", "edward25m");
                    k.SetValue("DisplayIcon", InstalledExe + ",0");
                    k.SetValue("InstallLocation", InstallDir);
                    k.SetValue("UninstallString", "\"" + InstalledExe + "\" --uninstall");
                    k.SetValue("URLInfoAbout", RepoUrl);
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    k.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
                }
            }
            catch (Exception ex) { Util.Log("uninstall entry: " + ex.Message); }
        }

        // ---------- Right-click menu ----------
        static readonly (string key, string text, string arg)[] FolderVerbs =
        {
            ("1analyze", "Analyze this folder", "--analyze"),
            ("2large", "Find large files here", "--large"),
            ("3dupes", "Find duplicates here", "--dupes"),
            ("4clean", "Clean up this folder", "--clean"),
            ("5protect", "Add to never-touch list", "--protect"),
        };
        static readonly (string key, string text, string arg)[] DriveVerbs =
        {
            ("1analyze", "Analyze this drive", "--analyze"),
            ("2large", "Find large files here", "--large"),
            ("3dupes", "Find duplicates here", "--dupes"),
            ("4clean", "Clean up this drive", "--cleandrive"),
            ("5health", "Check drive health", "--health"),
        };

        public static void RegisterContextMenu(string exe)
        {
            Register(@"SOFTWARE\Classes\Directory\shell\StorageManager", exe, FolderVerbs);
            Register(@"SOFTWARE\Classes\Drive\shell\StorageManager", exe, DriveVerbs);
        }

        static void Register(string baseKey, string exe, (string key, string text, string arg)[] verbs)
        {
            try
            {
                Registry.LocalMachine.DeleteSubKeyTree(baseKey, false);
                using (var k = Registry.LocalMachine.CreateSubKey(baseKey))
                {
                    k.SetValue("MUIVerb", "Storage manager");
                    k.SetValue("Icon", "\"" + exe + "\",0");
                    k.SetValue("SubCommands", "");
                    foreach (var v in verbs)
                        using (var s = k.CreateSubKey(@"shell\" + v.key))
                        {
                            s.SetValue("MUIVerb", v.text);
                            if (v.arg == "--protect") s.SetValue("CommandFlags", 0x20, RegistryValueKind.DWord); // separator before
                            using (var c = s.CreateSubKey("command"))
                                c.SetValue("", "\"" + exe + "\" " + v.arg + " \"%1\"");
                        }
                }
            }
            catch (Exception ex) { Util.Log("context menu: " + ex.Message); }
        }

        public static void UnregisterContextMenu()
        {
            try { Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Classes\Directory\shell\StorageManager", false); } catch { }
            try { Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Classes\Drive\shell\StorageManager", false); } catch { }
        }

        public static bool ContextMenuRegistered
        {
            get { using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Classes\Directory\shell\StorageManager")) return k != null; }
        }

        // ---------- Tray (low space warning) ----------
        /// <summary>Starts the warning tray at sign-in through Task Scheduler, so it runs without a permission prompt each time.</summary>
        public static void EnableTray(bool on)
        {
            Settings.SetBool("warnings", on);
            if (on)
            {
                var exe = IsInstalled ? InstalledExe : Util.ExePath;
                Util.Run("schtasks.exe", "/Create /F /TN \"" + TaskName + "\" /SC ONLOGON /RL HIGHEST /TR \"\\\"" + exe + "\\\" --tray\"", 30000);
                // the task's default "stop after 3 days" and "only on AC power" would break a tray app
                Util.PowerShell("$s = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit 0; Set-ScheduledTask -TaskName '" + TaskName + "' -Settings $s | Out-Null", 60000);
                Util.Run("schtasks.exe", "/Run /TN \"" + TaskName + "\"", 30000);
            }
            else
            {
                Util.Run("schtasks.exe", "/Delete /F /TN \"" + TaskName + "\"", 30000);
                foreach (var p in Process.GetProcessesByName("StorageManager"))
                {
                    if (p.Id == Process.GetCurrentProcess().Id) continue;
                    try { if (p.MainWindowHandle == IntPtr.Zero) p.Kill(); } catch { }
                }
            }
        }

        // ---------- Updates ----------
        public class UpdateInfo { public string Version; public string Url; public long Size; }

        /// <summary>Checks GitHub for a newer release. Returns null if there's none or GitHub can't be reached.</summary>
        public static UpdateInfo CheckForUpdate()
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
                using (var wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "StorageManager");
                    var json = wc.DownloadString("https://api.github.com/repos/edward25m/storage-manager/releases/latest");
                    Settings.Set("lastUpdateCheck", DateTime.Now.ToString("o"));
                    var m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?([0-9.]+)\"");
                    var u = Regex.Match(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+StorageManager\\.exe)\"");
                    if (!m.Success || !u.Success) return null;
                    var sz = Regex.Match(json, "\"size\"\\s*:\\s*([0-9]+)");
                    var latest = new Version(m.Groups[1].Value);
                    var cur = new Version(Version.Major, Version.Minor, Math.Max(0, Version.Build));
                    if (latest <= cur) return null;
                    return new UpdateInfo { Version = m.Groups[1].Value, Url = u.Groups[1].Value, Size = sz.Success ? long.Parse(sz.Groups[1].Value) : 0 };
                }
            }
            catch (Exception ex) { Util.Log("update check: " + ex.Message); return null; }
        }

        public static bool ShouldAutoCheck
        {
            get
            {
                DateTime last;
                return !DateTime.TryParse(Settings.Get("lastUpdateCheck", ""), null, System.Globalization.DateTimeStyles.RoundtripKind, out last) || (DateTime.Now - last).TotalHours >= 24;
            }
        }

        public static string DownloadPath => Path.Combine(Util.DataDir, "update", "StorageManager.exe");

        /// <summary>Checks the downloaded file looks like a real program before using it.</summary>
        public static bool IsValidDownload(string file)
        {
            try
            {
                var fi = new FileInfo(file);
                if (!fi.Exists || fi.Length < 100 * 1024) return false;
                using (var fs = File.OpenRead(file)) return fs.ReadByte() == 'M' && fs.ReadByte() == 'Z';
            }
            catch { return false; }
        }

        /// <summary>Puts the downloaded version in place of the installed (or running) copy and starts it.
        /// A running program can't be overwritten, but it can be renamed, so the old file becomes .old and is deleted on the next start.</summary>
        public static void ApplyUpdate(string downloaded)
        {
            var target = IsInstalled ? InstalledExe : Util.ExePath;
            foreach (var p in Process.GetProcessesByName("StorageManager"))
                if (p.Id != Process.GetCurrentProcess().Id) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
            var old = target + ".old";
            try { if (File.Exists(old)) File.Delete(old); } catch { }
            if (File.Exists(target)) File.Move(target, old);
            File.Copy(downloaded, target, true);
            try { File.Delete(downloaded); } catch { }
            Process.Start(new ProcessStartInfo(target, "--after-update") { UseShellExecute = true });
        }

        /// <summary>Runs in the new version straight after an update: tidies up and refreshes the registrations.</summary>
        public static void AfterUpdate()
        {
            try
            {
                var old = Util.ExePath + ".old";
                for (int i = 0; i < 10 && File.Exists(old); i++) { try { File.Delete(old); } catch { System.Threading.Thread.Sleep(500); } }
                if (IsInstalled && RunningFromInstall)
                {
                    RegisterContextMenu(InstalledExe);
                    RegisterUninstall();
                }
                if (Settings.GetBool("warnings", true)) EnableTray(true);
            }
            catch (Exception ex) { Util.Log("after update: " + ex.Message); }
        }

        public static void CleanupOldFiles()
        {
            try { var old = Util.ExePath + ".old"; if (File.Exists(old)) File.Delete(old); } catch { }
        }
    }
}
