using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

namespace StorageManager.Core
{
    public enum CleanKind { Auto, ReviewList, SystemAction }

    public class CleanItem
    {
        public string Path;
        public long Size;
        public DateTime Modified;
        public bool Checked;
        public string Note = "";
    }

    public class SysAction
    {
        public string Text;
        public Action Run;
        public bool Visible = true;
    }

    public class CleanupCategory
    {
        public string Id, Name, Desc;
        public Label Label;
        public CleanKind Kind;
        public bool Checked;
        public long Size, Count;
        public string Status = "";
        public Func<CleanupCategory, long> Measure;   // sets Size/Count, may fill Items
        public Func<CleanupCategory, long> Clean;     // returns bytes freed
        public List<CleanItem> Items = new List<CleanItem>();
        public List<SysAction> Actions = new List<SysAction>();
    }

    public static class Cleanup
    {
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHQueryRecycleBin(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);

        static IEnumerable<string> Users => Util.UserProfileDirs();
        static string Win => Util.WinDir;
        static string ProgData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        static long MeasurePaths(CleanupCategory c, IEnumerable<string> folders)
        {
            long total = 0, count = 0;
            foreach (var f in folders.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (Settings.IsNeverTouch(f)) continue;
                long n;
                total += Scanner.FolderSize(f, out n);
                count += n;
            }
            c.Size = total; c.Count = count;
            return total;
        }

        static long CleanPaths(IEnumerable<string> folders, Func<string, bool> filter = null)
        {
            long freed = 0;
            foreach (var f in folders.Distinct(StringComparer.OrdinalIgnoreCase))
                if (!Settings.IsNeverTouch(f)) freed += Deleter.EmptyFolder(f, filter);
            return freed;
        }

        static bool OlderThanADay(string f)
        {
            try { return (DateTime.Now - File.GetLastWriteTime(f)).TotalHours > 24; } catch { return false; }
        }

        static IEnumerable<string> TempFolders()
        {
            foreach (var u in Users) yield return Path.Combine(u, @"AppData\Local\Temp");
            yield return Path.Combine(Win, "Temp");
        }

        static IEnumerable<string> BrowserCacheFolders()
        {
            string[] chromium =
            {
                @"AppData\Local\Google\Chrome\User Data", @"AppData\Local\Microsoft\Edge\User Data",
                @"AppData\Local\BraveSoftware\Brave-Browser\User Data", @"AppData\Local\Vivaldi\User Data",
            };
            string[] cacheDirs = { "Cache", "Code Cache", "GPUCache", @"Service Worker\CacheStorage", @"Service Worker\ScriptCache" };
            foreach (var u in Users)
            {
                foreach (var b in chromium)
                {
                    var ud = Path.Combine(u, b);
                    if (!Directory.Exists(ud)) continue;
                    string[] profiles;
                    try { profiles = Directory.GetDirectories(ud); } catch { continue; }
                    foreach (var p in profiles)
                    {
                        var n = Path.GetFileName(p);
                        if (n != "Default" && !n.StartsWith("Profile ") && n != "Guest Profile" && n != "System Profile") continue;
                        foreach (var c in cacheDirs) yield return Path.Combine(p, c);
                    }
                    yield return Path.Combine(ud, "ShaderCache");
                    yield return Path.Combine(ud, "GrShaderCache");
                }
                foreach (var opera in new[] { @"AppData\Local\Opera Software\Opera Stable", @"AppData\Local\Opera Software\Opera GX Stable" })
                {
                    yield return Path.Combine(u, opera, "Cache");
                }
                var ff = Path.Combine(u, @"AppData\Local\Mozilla\Firefox\Profiles");
                if (Directory.Exists(ff))
                {
                    string[] profs;
                    try { profs = Directory.GetDirectories(ff); } catch { profs = new string[0]; }
                    foreach (var p in profs) yield return Path.Combine(p, "cache2");
                }
            }
        }

        static IEnumerable<string> CrashFolders()
        {
            yield return Path.Combine(Win, "Minidump");
            yield return Path.Combine(Win, "LiveKernelReports");
            yield return Path.Combine(ProgData, @"Microsoft\Windows\WER\ReportArchive");
            yield return Path.Combine(ProgData, @"Microsoft\Windows\WER\ReportQueue");
            foreach (var u in Users)
            {
                yield return Path.Combine(u, @"AppData\Local\CrashDumps");
                yield return Path.Combine(u, @"AppData\Local\Microsoft\Windows\WER\ReportArchive");
                yield return Path.Combine(u, @"AppData\Local\Microsoft\Windows\WER\ReportQueue");
            }
        }

        static IEnumerable<string> ThumbFiles()
        {
            foreach (var u in Users)
            {
                var d = Path.Combine(u, @"AppData\Local\Microsoft\Windows\Explorer");
                if (!Directory.Exists(d)) continue;
                string[] fs;
                try { fs = Directory.GetFiles(d, "thumbcache_*.db"); } catch { continue; }
                foreach (var f in fs) yield return f;
            }
        }

        public static long HiberfilSize()
        {
            try { var f = new FileInfo(Path.Combine(Util.SystemDrive, "hiberfil.sys")); return f.Exists ? f.Length : 0; } catch { return 0; }
        }

        public static long PagefileSize()
        {
            try { var f = new FileInfo(Path.Combine(Util.SystemDrive, "pagefile.sys")); return f.Exists ? f.Length : 0; } catch { return 0; }
        }

        public static long RestorePointsSize()
        {
            long total = 0;
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT UsedSpace FROM Win32_ShadowStorage"))
                    foreach (ManagementObject o in s.Get()) total += Convert.ToInt64(o["UsedSpace"] ?? 0L);
            }
            catch { }
            return total;
        }

        public static List<CleanupCategory> Build()
        {
            var list = new List<CleanupCategory>();

            list.Add(new CleanupCategory
            {
                Id = "temp", Name = "Temporary files", Label = Label.Safe, Kind = CleanKind.Auto, Checked = true,
                Desc = "Leftovers from installers and apps, for every user. Files from the last 24 hours are kept in case something is still using them.",
                Measure = c => MeasurePaths(c, TempFolders()),
                Clean = c => CleanPaths(TempFolders(), OlderThanADay),
            });
            list.Add(new CleanupCategory
            {
                Id = "browser", Name = "Browser caches", Label = Label.Safe, Kind = CleanKind.Auto, Checked = true,
                Desc = "Chrome, Edge, Firefox, Brave and Opera caches. Websites load a bit slower the first time afterwards. You stay signed in. Close browsers first for the best result.",
                Measure = c => MeasurePaths(c, BrowserCacheFolders()),
                Clean = c => CleanPaths(BrowserCacheFolders()),
            });
            list.Add(new CleanupCategory
            {
                Id = "recycle", Name = "Recycle Bin", Label = Label.Safe, Kind = CleanKind.Auto, Checked = false,
                Desc = "Files you already deleted. Empty it only when you're sure you don't want anything back.",
                Measure = c =>
                {
                    var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO)) };
                    try { SHQueryRecycleBin(null, ref info); } catch { }
                    c.Size = info.i64Size; c.Count = info.i64NumItems;
                    return c.Size;
                },
                Clean = c =>
                {
                    long before = c.Size;
                    try { SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4); } catch { }
                    return before;
                },
            });
            list.Add(new CleanupCategory
            {
                Id = "wu", Name = "Windows Update downloads", Label = Label.Safe, Kind = CleanKind.Auto, Checked = true,
                Desc = "Update files Windows already installed. Windows downloads again anything it still needs.",
                Measure = c => MeasurePaths(c, new[] { Path.Combine(Win, @"SoftwareDistribution\Download") }),
                Clean = c =>
                {
                    Util.Run("net.exe", "stop wuauserv /y", 60000);
                    Util.Run("net.exe", "stop bits /y", 60000);
                    long f = CleanPaths(new[] { Path.Combine(Win, @"SoftwareDistribution\Download") });
                    Util.Run("net.exe", "start bits", 60000);
                    Util.Run("net.exe", "start wuauserv", 60000);
                    return f;
                },
            });
            list.Add(new CleanupCategory
            {
                Id = "do", Name = "Delivery Optimization files", Label = Label.Safe, Kind = CleanKind.Auto, Checked = true,
                Desc = "Update pieces Windows keeps to share with other PCs.",
                Measure = c => MeasurePaths(c, new[] { Path.Combine(Win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache") }),
                Clean = c =>
                {
                    long before = c.Size;
                    Util.PowerShell("Delete-DeliveryOptimizationCache -Force -ErrorAction SilentlyContinue", 120000);
                    long n; long after = Scanner.FolderSize(Path.Combine(Win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache"), out n);
                    return Math.Max(0, before - after);
                },
            });
            list.Add(new CleanupCategory
            {
                Id = "thumbs", Name = "Thumbnail cache", Label = Label.Safe, Kind = CleanKind.Auto, Checked = true,
                Desc = "Small previews of pictures and videos. Rebuilt the next time you open a folder.",
                Measure = c =>
                {
                    long t = 0, n = 0;
                    foreach (var f in ThumbFiles()) { try { t += new FileInfo(f).Length; n++; } catch { } }
                    c.Size = t; c.Count = n; return t;
                },
                Clean = c =>
                {
                    long freed = 0;
                    foreach (var f in ThumbFiles()) { try { var l = new FileInfo(f).Length; File.Delete(f); freed += l; } catch { } }
                    return freed;
                },
            });
            list.Add(new CleanupCategory
            {
                Id = "crash", Name = "Crash dumps and error reports", Label = Label.Safe, Kind = CleanKind.Auto, Checked = true,
                Desc = "Memory dumps and reports saved after crashes. Only useful for technical debugging.",
                Measure = c =>
                {
                    MeasurePaths(c, CrashFolders());
                    try { var m = new FileInfo(Path.Combine(Win, "MEMORY.DMP")); if (m.Exists) { c.Size += m.Length; c.Count++; } } catch { }
                    return c.Size;
                },
                Clean = c =>
                {
                    long f = CleanPaths(CrashFolders());
                    try { var m = new FileInfo(Path.Combine(Win, "MEMORY.DMP")); if (m.Exists) { var l = m.Length; m.Delete(); f += l; } } catch { }
                    return f;
                },
            });

            // ---- Review ----
            list.Add(new CleanupCategory
            {
                Id = "installers", Name = "Old installers in Downloads", Label = Label.Review, Kind = CleanKind.ReviewList,
                Desc = "Setup files (.exe, .msi) older than 30 days in every user's Downloads folder. Tick the ones you no longer need. They go to the Recycle Bin.",
                Measure = c =>
                {
                    c.Items.Clear();
                    var exts = new[] { ".exe", ".msi", ".msix", ".appx", ".msixbundle", ".appxbundle" };
                    foreach (var u in Users)
                    {
                        var d = Path.Combine(u, "Downloads");
                        if (!Directory.Exists(d)) continue;
                        foreach (var f in Deleter.SafeEnumFiles(d))
                        {
                            try
                            {
                                if (!exts.Contains(Path.GetExtension(f).ToLowerInvariant())) continue;
                                if (Settings.IsNeverTouch(f)) continue;
                                var fi = new FileInfo(f);
                                if ((DateTime.Now - fi.LastWriteTime).TotalDays < 30) continue;
                                c.Items.Add(new CleanItem { Path = f, Size = fi.Length, Modified = fi.LastWriteTime });
                            }
                            catch { }
                        }
                    }
                    c.Items = c.Items.OrderByDescending(i => i.Size).ToList();
                    c.Size = c.Items.Sum(i => i.Size); c.Count = c.Items.Count;
                    return c.Size;
                },
                Clean = c => RecycleItems(c, "Old installer"),
            });
            list.Add(new CleanupCategory
            {
                Id = "winold", Name = "Previous Windows version (Windows.old)", Label = Label.Review, Kind = CleanKind.ReviewList,
                Desc = "Kept after a big Windows upgrade so you can roll back. Windows removes it by itself after about 10 days. Delete it once you're happy with the upgrade. This can't be undone.",
                Measure = c =>
                {
                    c.Items.Clear();
                    var d = Path.Combine(Util.SystemDrive, "Windows.old");
                    if (Directory.Exists(d))
                    {
                        long n; long s = Scanner.FolderSize(d, out n);
                        c.Items.Add(new CleanItem { Path = d, Size = s, Modified = Directory.GetCreationTime(d), Note = "Can't be undone" });
                    }
                    c.Size = c.Items.Sum(i => i.Size); c.Count = c.Items.Count;
                    return c.Size;
                },
                Clean = c =>
                {
                    long freed = 0;
                    foreach (var it in c.Items.Where(i => i.Checked))
                    {
                        Util.Run("takeown.exe", "/F \"" + it.Path + "\" /R /A /D Y", 1800000);
                        Util.Run("icacls.exe", "\"" + it.Path + "\" /grant *S-1-5-32-544:F /T /C /Q", 1800000);
                        Util.Run("cmd.exe", "/c rd /s /q \"" + it.Path + "\"", 1800000);
                        if (!Directory.Exists(it.Path)) { freed += it.Size; ActionLog.Add("Delete", "Removed Windows.old", it.Path, it.Size); }
                    }
                    return freed;
                },
            });
            list.Add(new CleanupCategory
            {
                Id = "leftovers", Name = "Leftovers from uninstalled programs", Label = Label.Review, Kind = CleanKind.ReviewList,
                Desc = "Big app folders that don't match any installed program. This is a best guess, so check each one. They go to the Recycle Bin.",
                Measure = c =>
                {
                    c.Items = Apps.FindLeftovers();
                    c.Size = c.Items.Sum(i => i.Size); c.Count = c.Items.Count;
                    return c.Size;
                },
                Clean = c => RecycleItems(c, "Program leftover"),
            });

            // ---- System ----
            var hib = new CleanupCategory
            {
                Id = "hiber", Name = "Hibernation file", Label = Label.System, Kind = CleanKind.SystemAction,
                Desc = "Lets the laptop hibernate and start fast. Turning hibernation off removes the file, but Fast Startup and hibernate stop working.",
                Measure = c => { c.Size = HiberfilSize(); c.Status = c.Size > 0 ? "On" : "Off"; return c.Size; },
            };
            hib.Actions.Add(new SysAction { Text = "Turn off hibernation", Run = () => { long s = HiberfilSize(); Util.Run("powercfg.exe", "/h off"); ActionLog.Add("System", "Turned off hibernation", "powercfg", s, "hibernate-on"); } });
            hib.Actions.Add(new SysAction { Text = "Turn on hibernation", Run = () => { Util.Run("powercfg.exe", "/h on"); ActionLog.Add("System", "Turned on hibernation", "powercfg", 0); } });
            list.Add(hib);

            var rp = new CleanupCategory
            {
                Id = "restore", Name = "System Restore points", Label = Label.System, Kind = CleanKind.SystemAction,
                Desc = "Snapshots that let you undo system changes. You can lower the space they use in System Protection settings.",
                Measure = c => { c.Size = RestorePointsSize(); return c.Size; },
            };
            rp.Actions.Add(new SysAction { Text = "Open System Protection", Run = () => Util.Open(Path.Combine(Win, @"System32\SystemPropertiesProtection.exe")) });
            list.Add(rp);

            var comp = new CleanupCategory
            {
                Id = "winsxs", Name = "Windows component store (WinSxS)", Label = Label.System, Kind = CleanKind.SystemAction,
                Desc = "Older versions of Windows parts kept after updates. Its size looks bigger than it is, because many files are shared with System32. Use the official clean-up, never delete it by hand.",
                Measure = c => { c.Size = 0; c.Status = "Size shown in Explore"; return 0; },
            };
            comp.Actions.Add(new SysAction { Text = "Run Windows component clean-up", Run = () => { Util.RunVisible("Dism.exe /Online /Cleanup-Image /StartComponentCleanup & echo. & echo Done. You can close this window.", "Windows component clean-up"); ActionLog.Add("System", "Ran Windows component clean-up", "DISM", 0); } });
            list.Add(comp);

            var pf = new CleanupCategory
            {
                Id = "pagefile", Name = "Page file (virtual memory)", Label = Label.System, Kind = CleanKind.SystemAction,
                Desc = "Used by Windows when memory is full. Leave it on automatic unless you know what you're doing.",
                Measure = c => { c.Size = PagefileSize(); return c.Size; },
            };
            pf.Actions.Add(new SysAction { Text = "Open performance settings", Run = () => Util.Open(Path.Combine(Win, @"System32\SystemPropertiesPerformance.exe")) });
            list.Add(pf);

            return list;
        }

        static long RecycleItems(CleanupCategory c, string what)
        {
            long freed = 0;
            foreach (var it in c.Items.Where(i => i.Checked).ToList())
            {
                if (Settings.IsNeverTouch(it.Path)) continue;
                string err;
                if (Deleter.Recycle(it.Path, out err))
                {
                    freed += it.Size;
                    ActionLog.Add("Recycle", what + ": " + Path.GetFileName(it.Path), it.Path, it.Size);
                    c.Items.Remove(it);
                }
            }
            return freed;
        }
    }
}
