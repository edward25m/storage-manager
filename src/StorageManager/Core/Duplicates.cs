using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace StorageManager.Core
{
    public class DupFile
    {
        public string Path;
        public long Length;        // real file length
        public long OnDisk;
        public DateTime Modified, Created;
        public bool Keep;
    }

    public class DupGroup
    {
        public List<DupFile> Files = new List<DupFile>();
        public long Wasted => Files.Count > 1 ? Files[0].OnDisk * (Files.Count - 1) : 0;
    }

    public class DupProgress
    {
        public int Stage;          // 1 grouping, 2 quick check, 3 full check
        public long Done, Total;
        public string Current = "";
    }

    /// <summary>Finds files with identical content: group by size, compare first and last 64 KB, then full content hash.</summary>
    public static class Duplicates
    {
        const int Chunk = 64 * 1024;

        public static List<DupGroup> Find(IEnumerable<string> files, long minSize, DupProgress prog, CancellationToken ct)
        {
            prog.Stage = 1;
            var bySize = new Dictionary<long, List<DupFile>>();
            foreach (var f in files)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var fi = new FileInfo(f);
                    if (fi.Length < minSize) continue;
                    if ((fi.Attributes & (FileAttributes)0x400000) != 0 || (fi.Attributes & FileAttributes.Offline) != 0) continue; // cloud-only
                    if (Settings.IsNeverTouch(f)) continue;
                    var v = Classifier.Classify(f, false);
                    if (v.Label == Label.System) continue;
                    List<DupFile> l;
                    if (!bySize.TryGetValue(fi.Length, out l)) bySize[fi.Length] = l = new List<DupFile>();
                    l.Add(new DupFile { Path = f, Length = fi.Length, OnDisk = fi.Length, Modified = fi.LastWriteTime, Created = fi.CreationTime });
                    prog.Done++;
                }
                catch { }
            }
            var candidates = bySize.Values.Where(l => l.Count > 1).ToList();

            // quick check
            prog.Stage = 2; prog.Done = 0; prog.Total = candidates.Sum(l => l.Count);
            var stage2 = new List<List<DupFile>>();
            foreach (var group in candidates)
            {
                foreach (var g in SplitBy(group, f => QuickHash(f.Path, f.Length), prog, ct)) stage2.Add(g);
            }

            // full check
            prog.Stage = 3; prog.Done = 0; prog.Total = stage2.Sum(l => l.Count);
            var result = new List<DupGroup>();
            foreach (var group in stage2)
            {
                var full = group[0].Length <= Chunk * 2 ? new List<List<DupFile>> { group } : SplitBy(group, f => FullHash(f.Path, ct), prog, ct);
                foreach (var g in full)
                {
                    var dg = new DupGroup { Files = g };
                    PickKeeper(dg);
                    result.Add(dg);
                }
            }
            return result.OrderByDescending(g => g.Wasted).ToList();
        }

        static List<List<DupFile>> SplitBy(List<DupFile> group, Func<DupFile, string> key, DupProgress prog, CancellationToken ct)
        {
            var d = new Dictionary<string, List<DupFile>>();
            foreach (var f in group)
            {
                ct.ThrowIfCancellationRequested();
                prog.Current = f.Path;
                string k;
                try { k = key(f); } catch { prog.Done++; continue; }
                prog.Done++;
                if (k == null) continue;
                List<DupFile> l;
                if (!d.TryGetValue(k, out l)) d[k] = l = new List<DupFile>();
                l.Add(f);
            }
            return d.Values.Where(l => l.Count > 1).ToList();
        }

        static string QuickHash(string path, long len)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, Chunk))
            using (var md5 = MD5.Create())
            {
                var buf = new byte[Chunk];
                int n = fs.Read(buf, 0, buf.Length);
                md5.TransformBlock(buf, 0, n, null, 0);
                if (len > Chunk * 2)
                {
                    fs.Seek(-Chunk, SeekOrigin.End);
                    n = fs.Read(buf, 0, buf.Length);
                }
                md5.TransformFinalBlock(buf, 0, n);
                return Convert.ToBase64String(md5.Hash);
            }
        }

        static string FullHash(string path, CancellationToken ct)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1024 * 1024))
            using (var sha = SHA256.Create())
            {
                var buf = new byte[1024 * 1024];
                int n;
                while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    sha.TransformBlock(buf, 0, n, null, 0);
                }
                sha.TransformFinalBlock(buf, 0, 0);
                return Convert.ToBase64String(sha.Hash);
            }
        }

        static readonly string[] LessPreferred = { @"\Downloads\", @"\Temp\", @"\AppData\", @"\Recycle", @"\Desktop\", @"\WhatsApp" };

        /// <summary>Keeps the copy in the best place (not Downloads/Temp/Desktop), then the oldest one.</summary>
        public static void PickKeeper(DupGroup g)
        {
            foreach (var f in g.Files) f.Keep = false;
            var best = g.Files
                .OrderBy(f => LessPreferred.Count(p => f.Path.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0))
                .ThenBy(f => f.Created)
                .First();
            best.Keep = true;
        }
    }
}
