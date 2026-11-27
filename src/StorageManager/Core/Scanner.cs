using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace StorageManager.Core
{
    public sealed class Node
    {
        public string Name;
        public Node Parent;
        public List<Node> Children;   // null for files
        public long Size;             // actual space on disk (allocated)
        public long Files;            // number of files below (1 for a file)
        public long Modified;         // FILETIME ticks (UTC)
        public bool Denied;           // could not read this folder
        public bool Reparse;          // junction/symlink, not followed

        public bool IsDir => Children != null;

        public string FullPath
        {
            get
            {
                if (Parent == null) return Name;
                var stack = new List<string>();
                var n = this;
                while (n.Parent != null) { stack.Add(n.Name); n = n.Parent; }
                stack.Reverse();
                return n.Name.TrimEnd('\\') + "\\" + string.Join("\\", stack);
            }
        }

        public DateTime ModifiedLocal => Modified > 0 ? DateTime.FromFileTimeUtc(Modified).ToLocalTime() : DateTime.MinValue;

        public int Depth { get { int d = 0; var n = Parent; while (n != null) { d++; n = n.Parent; } return d; } }

        public Node Find(string fullPath)
        {
            var root = this;
            while (root.Parent != null) root = root.Parent;
            var rel = fullPath.Length > root.Name.Length ? fullPath.Substring(root.Name.TrimEnd('\\').Length).Trim('\\') : "";
            var n = root;
            if (rel.Length == 0) return n;
            foreach (var part in rel.Split('\\'))
            {
                if (n.Children == null) return null;
                Node next = null;
                foreach (var c in n.Children) if (string.Equals(c.Name, part, StringComparison.OrdinalIgnoreCase)) { next = c; break; }
                if (next == null) return null;
                n = next;
            }
            return n;
        }
    }

    public sealed class ScanResult
    {
        public string Drive;            // "C:\\"
        public Node Root;
        public DateTime When;
        public TimeSpan Took;
        public long DriveTotal, DriveFree;
        public long DeniedFolders;
        public long UsedOnDrive => DriveTotal - DriveFree;
        public long Unaccounted => Math.Max(0, UsedOnDrive - Root.Size);
    }

    public sealed class ScanProgress
    {
        public long Files, Folders, Bytes;
        public string Current = "";
    }

    /// <summary>Fast multi-threaded file system scanner using FindFirstFileEx with large fetch.
    /// Measures actual space on disk (cloud-only OneDrive files count as ~0). Does not follow junctions.</summary>
    public static class Scanner
    {
        // Every field is 4 bytes, matching the Windows layout exactly. (Using 8-byte fields here
        // made .NET insert padding, which shifted every value and produced impossible file sizes.)
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
        struct WIN32_FIND_DATA
        {
            public uint dwFileAttributes;
            public uint ftCreationLow, ftCreationHigh;
            public uint ftLastAccessLow, ftLastAccessHigh;
            public uint ftLastWriteLow;
            public uint ftLastWriteHigh;
            public uint nFileSizeHigh;
            public uint nFileSizeLow;
            public uint dwReserved0;
            public uint dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFileExW(string lpFileName, int fInfoLevelId, out WIN32_FIND_DATA lpFindFileData, int fSearchOp, IntPtr lpSearchFilter, int dwAdditionalFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool FindNextFileW(IntPtr hFindFile, out WIN32_FIND_DATA lpFindFileData);

        [DllImport("kernel32.dll")]
        static extern bool FindClose(IntPtr hFindFile);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetCompressedFileSizeW(string lpFileName, out uint lpFileSizeHigh);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetDiskFreeSpaceW(string root, out uint sectorsPerCluster, out uint bytesPerSector, out uint freeClusters, out uint totalClusters);

        const int FindExInfoBasic = 1;
        const int FIND_FIRST_EX_LARGE_FETCH = 2;
        const uint ATTR_DIRECTORY = 0x10, ATTR_REPARSE = 0x400, ATTR_SPARSE = 0x200, ATTR_COMPRESSED = 0x800,
                   ATTR_OFFLINE = 0x1000, ATTR_RECALL_ON_OPEN = 0x40000, ATTR_RECALL_ON_DATA = 0x400000;

        public static long ClusterSize(string root)
        {
            try
            {
                uint spc, bps, f, t;
                if (GetDiskFreeSpaceW(root, out spc, out bps, out f, out t)) return (long)spc * bps;
            }
            catch { }
            return 4096;
        }

        public static ScanResult Scan(string path, ScanProgress progress, CancellationToken ct)
        {
            var started = DateTime.Now;
            var root = new Node { Name = path.TrimEnd('\\') + (path.Length <= 3 ? "\\" : ""), Children = new List<Node>() };
            if (path.Length <= 3) root.Name = path.Substring(0, 2) + "\\";
            long cluster = ClusterSize(Path.GetPathRoot(path));
            long denied = 0;
            ScanDir(root, root.Name.TrimEnd('\\'), 0, cluster, progress, ct, ref denied);
            ct.ThrowIfCancellationRequested();
            Aggregate(root);
            var res = new ScanResult { Drive = Path.GetPathRoot(path), Root = root, When = DateTime.Now, Took = DateTime.Now - started, DeniedFolders = denied };
            try
            {
                var di = new DriveInfo(res.Drive);
                res.DriveTotal = di.TotalSize;
                res.DriveFree = di.TotalFreeSpace;
            }
            catch { }
            return res;
        }

        static void ScanDir(Node node, string path, int depth, long cluster, ScanProgress progress, CancellationToken ct, ref long denied)
        {
            if (ct.IsCancellationRequested) return;
            WIN32_FIND_DATA fd;
            var h = FindFirstFileExW(Util.LongPath(path) + "\\*", FindExInfoBasic, out fd, 0, IntPtr.Zero, FIND_FIRST_EX_LARGE_FETCH);
            if (h == new IntPtr(-1))
            {
                node.Denied = true;
                Interlocked.Increment(ref denied);
                return;
            }
            var subdirs = new List<Node>();
            try
            {
                do
                {
                    var name = fd.cFileName;
                    if (name == "." || name == "..") continue;
                    long mod = ((long)fd.ftLastWriteHigh << 32) | fd.ftLastWriteLow;
                    if ((fd.dwFileAttributes & ATTR_DIRECTORY) != 0)
                    {
                        var c = new Node { Name = name, Parent = node, Children = new List<Node>(), Modified = mod };
                        node.Children.Add(c);
                        if ((fd.dwFileAttributes & ATTR_REPARSE) != 0) c.Reparse = true;
                        else subdirs.Add(c);
                    }
                    else
                    {
                        long size = ((long)fd.nFileSizeHigh << 32) | fd.nFileSizeLow;
                        long onDisk;
                        uint a = fd.dwFileAttributes;
                        if ((a & (ATTR_SPARSE | ATTR_COMPRESSED | ATTR_OFFLINE | ATTR_RECALL_ON_OPEN | ATTR_RECALL_ON_DATA)) != 0)
                        {
                            uint hi;
                            uint lo = GetCompressedFileSizeW(Util.LongPath(path + "\\" + name), out hi);
                            if (lo == 0xFFFFFFFF && Marshal.GetLastWin32Error() != 0) onDisk = 0;
                            else onDisk = ((long)hi << 32) | lo;
                            onDisk = (onDisk + cluster - 1) / cluster * cluster;
                        }
                        else if (size < 700) onDisk = 0; // small files live inside the MFT record
                        else onDisk = (size + cluster - 1) / cluster * cluster;
                        var f = new Node { Name = name, Parent = node, Size = onDisk, Files = 1, Modified = mod };
                        node.Children.Add(f);
                        Interlocked.Increment(ref progress.Files);
                        Interlocked.Add(ref progress.Bytes, onDisk);
                    }
                } while (FindNextFileW(h, out fd));
            }
            finally { FindClose(h); }

            Interlocked.Increment(ref progress.Folders);
            progress.Current = path;

            if (depth < 4 && subdirs.Count > 1)
            {
                long localDenied = 0;
                Parallel.ForEach(subdirs, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount), CancellationToken = ct }, c =>
                {
                    long d = 0;
                    ScanDir(c, path + "\\" + c.Name, depth + 1, cluster, progress, ct, ref d);
                    Interlocked.Add(ref localDenied, d);
                });
                Interlocked.Add(ref denied, localDenied);
            }
            else
            {
                foreach (var c in subdirs) ScanDir(c, path + "\\" + c.Name, depth + 1, cluster, progress, ct, ref denied);
            }
        }

        public static void Aggregate(Node n)
        {
            if (n.Children == null) return;
            long size = 0, files = 0, mod = n.Modified;
            foreach (var c in n.Children)
            {
                if (c.Children != null) Aggregate(c);
                size += c.Size;
                files += c.Files;
                if (c.Modified > mod) mod = c.Modified;
            }
            n.Size = size;
            n.Files = files;
            n.Modified = mod;
            n.Children.Sort((a, b) => b.Size.CompareTo(a.Size));
        }

        /// <summary>Removes a node after it was deleted and updates parents.</summary>
        public static void RemoveNode(Node n)
        {
            if (n.Parent == null) return;
            n.Parent.Children.Remove(n);
            var p = n.Parent;
            while (p != null) { p.Size -= n.Size; p.Files -= n.Files; p = p.Parent; }
        }

        public static IEnumerable<Node> AllFiles(Node n)
        {
            var stack = new Stack<Node>();
            stack.Push(n);
            while (stack.Count > 0)
            {
                var x = stack.Pop();
                if (x.Children == null) { yield return x; continue; }
                foreach (var c in x.Children) stack.Push(c);
            }
        }

        /// <summary>Measures a folder's size quickly (used by cleanup categories).</summary>
        public static long FolderSize(string path, out long files)
        {
            files = 0;
            if (!Directory.Exists(path)) return 0;
            var p = new ScanProgress();
            var root = new Node { Name = path, Children = new List<Node>() };
            long denied = 0;
            ScanDir(root, path.TrimEnd('\\'), 5, ClusterSize(Path.GetPathRoot(path)), p, CancellationToken.None, ref denied);
            files = p.Files;
            return p.Bytes;
        }
    }
}
