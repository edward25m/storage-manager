using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;

namespace StorageManager.Core
{
    public class DriveEntry
    {
        public string Root;          // "C:\\"
        public string Label;
        public long Total, Free;
        public bool External;        // USB / removable
        public string Media = "";    // "SSD", "Hard disk", "" unknown
        public int DiskNumber = -1;
        public double FreePercent => Total > 0 ? Free * 100.0 / Total : 0;
        public string Display => (string.IsNullOrEmpty(Label) ? (External ? "External drive" : "Local disk") : Label) + " (" + Root.TrimEnd('\\') + ")";
    }

    public static class Drives
    {
        static Dictionary<string, (int disk, int media, int bus)> cache;

        /// <summary>Maps drive letters to physical disk info (media type, bus) via the Windows Storage WMI provider.</summary>
        static void LoadDiskMap()
        {
            if (cache != null) return;
            cache = new Dictionary<string, (int, int, int)>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
                var disks = new Dictionary<int, (int media, int bus)>();
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DeviceId, MediaType, BusType FROM MSFT_PhysicalDisk")))
                    foreach (ManagementObject o in s.Get())
                    {
                        int id = Util.ParseInt(Convert.ToString(o["DeviceId"]));
                        disks[id] = (Convert.ToInt32(o["MediaType"] ?? 0), Convert.ToInt32(o["BusType"] ?? 0));
                    }
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DriveLetter, DiskNumber FROM MSFT_Partition")))
                    foreach (ManagementObject o in s.Get())
                    {
                        var letter = o["DriveLetter"];
                        if (letter == null) continue;
                        char c = Convert.ToChar(letter);
                        if (c == '\0' || c == ' ') continue;
                        int dn = Convert.ToInt32(o["DiskNumber"]);
                        (int media, int bus) info;
                        disks.TryGetValue(dn, out info);
                        cache[c + ":\\"] = (dn, info.media, info.bus);
                    }
            }
            catch (Exception ex) { Util.Log("disk map: " + ex.Message); }
        }

        public static List<DriveEntry> List()
        {
            LoadDiskMap();
            var list = new List<DriveEntry>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    var e = new DriveEntry { Root = d.Name, Label = d.VolumeLabel, Total = d.TotalSize, Free = d.TotalFreeSpace };
                    e.External = d.DriveType == DriveType.Removable;
                    (int disk, int media, int bus) info;
                    if (cache.TryGetValue(d.Name, out info))
                    {
                        e.DiskNumber = info.disk;
                        if (info.media == 4) e.Media = "SSD";
                        else if (info.media == 3) e.Media = "Hard disk";
                        if (info.bus == 7 || info.bus == 12) e.External = true; // USB, SD
                    }
                    list.Add(e);
                }
                catch { }
            }
            return list.OrderBy(x => x.External).ThenBy(x => x.Root).ToList();
        }

        public static void Refresh() { cache = null; }
    }

    public static class Deleter
    {
        /// <summary>Sends a file or folder to the Recycle Bin (permanent on drives without one). Returns true on success.</summary>
        public static bool Recycle(string path, out string error)
        {
            error = null;
            try
            {
                if (Directory.Exists(path))
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin, Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
                else if (File.Exists(path))
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin, Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
                return !File.Exists(path) && !Directory.Exists(path);
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        /// <summary>Permanently deletes the contents of a folder (temp/cache). Files in use are skipped quietly. Returns bytes freed.</summary>
        public static long EmptyFolder(string folder, Func<string, bool> filter = null, bool removeSubfolders = true)
        {
            long freed = 0;
            if (!Directory.Exists(folder)) return 0;
            try
            {
                foreach (var f in SafeEnumFiles(folder))
                {
                    if (filter != null && !filter(f)) continue;
                    if (Settings.IsNeverTouch(f)) continue;
                    try
                    {
                        var fi = new FileInfo(f);
                        long len = fi.Length;
                        if ((fi.Attributes & FileAttributes.ReadOnly) != 0) fi.Attributes &= ~FileAttributes.ReadOnly;
                        fi.Delete();
                        freed += len;
                    }
                    catch { }
                }
                if (removeSubfolders)
                    foreach (var d in Directory.GetDirectories(folder))
                        DeleteEmptyDirs(d);
            }
            catch { }
            return freed;
        }

        static void DeleteEmptyDirs(string d)
        {
            try
            {
                if ((new DirectoryInfo(d).Attributes & FileAttributes.ReparsePoint) != 0) return;
                foreach (var s in Directory.GetDirectories(d)) DeleteEmptyDirs(s);
                if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
            }
            catch { }
        }

        public static IEnumerable<string> SafeEnumFiles(string root)
        {
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var dir = stack.Pop();
                string[] files = null, dirs = null;
                try { files = Directory.GetFiles(dir); } catch { }
                try { dirs = Directory.GetDirectories(dir); } catch { }
                if (files != null) foreach (var f in files) yield return f;
                if (dirs != null)
                    foreach (var d in dirs)
                    {
                        try { if ((new DirectoryInfo(d).Attributes & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                        stack.Push(d);
                    }
            }
        }
    }
}
