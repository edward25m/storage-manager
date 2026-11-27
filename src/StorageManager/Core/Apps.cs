using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace StorageManager.Core
{
    public class InstalledApp
    {
        public string Name, Publisher, Version, InstallLocation, UninstallString, DisplayIcon, RegKey;
        public long Size;
        public DateTime Installed, LastUsed;
        public bool SizeFromScan;
    }

    public static class Apps
    {
        public static List<InstalledApp> List()
        {
            var result = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);
            Read(RegistryHive.LocalMachine, RegistryView.Registry64, result);
            Read(RegistryHive.LocalMachine, RegistryView.Registry32, result);
            Read(RegistryHive.CurrentUser, RegistryView.Default, result);
            var prefetch = PrefetchTimes();
            foreach (var a in result.Values)
            {
                var exe = ExeFromIcon(a.DisplayIcon);
                if (exe != null)
                {
                    DateTime t;
                    if (prefetch.TryGetValue(Path.GetFileName(exe).ToUpperInvariant(), out t)) a.LastUsed = t;
                }
            }
            return result.Values.OrderByDescending(a => a.Size).ToList();
        }

        static void Read(RegistryHive hive, RegistryView view, Dictionary<string, InstalledApp> result)
        {
            try
            {
                using (var b = RegistryKey.OpenBaseKey(hive, view))
                using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                {
                    if (k == null) return;
                    foreach (var sub in k.GetSubKeyNames())
                    {
                        try
                        {
                            using (var s = k.OpenSubKey(sub))
                            {
                                var name = s.GetValue("DisplayName") as string;
                                if (string.IsNullOrWhiteSpace(name)) continue;
                                if (Convert.ToInt32(s.GetValue("SystemComponent") ?? 0) == 1) continue;
                                if (s.GetValue("ParentKeyName") != null) continue; // updates/patches
                                var uninst = s.GetValue("UninstallString") as string;
                                if (string.IsNullOrWhiteSpace(uninst)) continue;
                                var a = new InstalledApp
                                {
                                    Name = name.Trim(),
                                    Publisher = (s.GetValue("Publisher") as string ?? "").Trim(),
                                    Version = s.GetValue("DisplayVersion") as string ?? "",
                                    InstallLocation = (s.GetValue("InstallLocation") as string ?? "").Trim().Trim('"'),
                                    UninstallString = uninst,
                                    DisplayIcon = s.GetValue("DisplayIcon") as string ?? "",
                                    RegKey = hive + "\\" + sub,
                                    Size = Convert.ToInt64(s.GetValue("EstimatedSize") ?? 0) * 1024,
                                };
                                var date = s.GetValue("InstallDate") as string;
                                DateTime d;
                                if (date != null && date.Length == 8 && DateTime.TryParseExact(date, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out d)) a.Installed = d;
                                if (!result.ContainsKey(a.Name)) result[a.Name] = a;
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        static string ExeFromIcon(string icon)
        {
            if (string.IsNullOrWhiteSpace(icon)) return null;
            var s = icon.Trim().Trim('"');
            var comma = s.LastIndexOf(',');
            if (comma > 2) s = s.Substring(0, comma).Trim('"');
            return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s : null;
        }

        /// <summary>Windows Prefetch files are updated each time a program runs, so they show when it was last used.</summary>
        static Dictionary<string, DateTime> PrefetchTimes()
        {
            var d = new Dictionary<string, DateTime>();
            try
            {
                foreach (var f in Directory.GetFiles(Path.Combine(Util.WinDir, "Prefetch"), "*.pf"))
                {
                    var n = Path.GetFileNameWithoutExtension(f);
                    var dash = n.LastIndexOf('-');
                    if (dash <= 0) continue;
                    var exe = n.Substring(0, dash).ToUpperInvariant();
                    var t = File.GetLastWriteTime(f);
                    DateTime old;
                    if (!d.TryGetValue(exe, out old) || t > old) d[exe] = t;
                }
            }
            catch { }
            return d;
        }

        public static bool Uninstall(InstalledApp a)
        {
            try
            {
                var cmd = a.UninstallString.Trim();
                string file, args;
                if (cmd.StartsWith("\""))
                {
                    int end = cmd.IndexOf('"', 1);
                    file = cmd.Substring(1, end - 1);
                    args = cmd.Substring(end + 1).Trim();
                }
                else if (cmd.StartsWith("MsiExec", StringComparison.OrdinalIgnoreCase))
                {
                    file = "msiexec.exe";
                    args = cmd.Substring(cmd.IndexOf(' ') + 1).Replace("/I{", "/X{").Replace("/i{", "/X{");
                }
                else
                {
                    int exe = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                    if (exe > 0) { file = cmd.Substring(0, exe + 4); args = cmd.Substring(exe + 4).Trim(); }
                    else { file = cmd; args = ""; }
                }
                using (var p = Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true }))
                    p?.WaitForExit();
                ActionLog.Add("Uninstall", "Uninstalled " + a.Name, a.Name, a.Size);
                return true;
            }
            catch (Exception ex) { Util.Log("uninstall: " + ex.Message); return false; }
        }

        static readonly string[] KnownSystemFolders =
        {
            "Microsoft", "Packages", "Temp", "Windows", "Package Cache", "Programs", "Comms", "ConnectedDevicesPlatform", "D3DSCache",
            "PeerDistRepub", "PlaceholderTileLogoFolder", "Publishers", "VirtualStore", "History", "CrashDumps", "SquirrelTemp",
            "Microsoft Help", "regid.1991-06.com.microsoft", "ssh", "USOPrivate", "USOShared", "WindowsHolographicDevices", "Intel",
            "NVIDIA", "NVIDIA Corporation", "AMD", "Realtek", "Common Files", "Windows Defender", "Windows Mail", "Windows Media Player",
            "Windows NT", "Windows Photo Viewer", "Windows Sidebar", "WindowsApps", "WindowsPowerShell", "Internet Explorer", "ModifiableWindowsApps",
            "Reference Assemblies", "MSBuild", "dotnet", "IIS", "IIS Express", "Uninstall Information", "Google", "Mozilla", "Adobe", "Apple",
            "Package Cache", "Application Data", "Desktop", "Documents", "Start Menu", "Templates", "Favorites", "StorageManager", "Lenovo", "HP", "Dell",
            "Sun", "Oracle", "Java", "Python", "pip", "npm", "npm-cache", "NuGet", "Steam", "Epic", "Origin", "EA Games", "Ubisoft", "Battle.net", "Blizzard Entertainment"
        };

        /// <summary>Finds big program-data folders whose names match no installed program. A best guess, always shown for review.</summary>
        public static List<CleanItem> FindLeftovers()
        {
            var apps = List();
            var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in apps)
            {
                foreach (var w in Tokens(a.Name)) words.Add(w);
                foreach (var w in Tokens(a.Publisher)) words.Add(w);
                if (!string.IsNullOrEmpty(a.InstallLocation)) foreach (var w in Tokens(Path.GetFileName(a.InstallLocation.TrimEnd('\\')))) words.Add(w);
            }
            // Store apps and running processes count as installed too
            try { foreach (var p in Process.GetProcesses()) foreach (var w in Tokens(p.ProcessName)) words.Add(w); } catch { }

            var roots = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            };
            foreach (var u in Util.UserProfileDirs())
            {
                roots.Add(Path.Combine(u, @"AppData\Local"));
                roots.Add(Path.Combine(u, @"AppData\Roaming"));
            }

            var items = new List<CleanItem>();
            foreach (var r in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string[] dirs;
                try { dirs = Directory.GetDirectories(r); } catch { continue; }
                foreach (var d in dirs)
                {
                    var name = Path.GetFileName(d);
                    if (KnownSystemFolders.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
                    if (name.StartsWith(".") || name.StartsWith("{")) continue;
                    if (Settings.IsNeverTouch(d)) continue;
                    var toks = Tokens(name).ToList();
                    if (toks.Count == 0 || toks.Any(t => words.Contains(t))) continue;
                    try { if ((new DirectoryInfo(d).Attributes & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                    long n; long size = Scanner.FolderSize(d, out n);
                    if (size < 50L * 1024 * 1024) continue;
                    DateTime mod = DateTime.MinValue;
                    try { mod = Directory.GetLastWriteTime(d); } catch { }
                    items.Add(new CleanItem { Path = d, Size = size, Modified = mod, Note = "No installed program matches \"" + name + "\"" });
                }
            }
            return items.OrderByDescending(i => i.Size).ToList();
        }

        static IEnumerable<string> Tokens(string s)
        {
            if (string.IsNullOrEmpty(s)) yield break;
            var parts = s.Split(new[] { ' ', '.', '-', '_', '(', ')', ',', '\\', '/', '&', '+' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var p in parts)
            {
                if (p.Length < 3) continue;
                var low = p.ToLowerInvariant();
                if (low == "inc" || low == "ltd" || low == "llc" || low == "corporation" || low == "corp" || low == "the" || low == "software" || low == "x64" || low == "x86" || low == "for" || low == "and" || low == "app" || low == "data" || low == "studio" || low == "update" || low == "setup" || low == "version" || low == "windows")
                    continue;
                yield return p;
            }
        }
    }
}
