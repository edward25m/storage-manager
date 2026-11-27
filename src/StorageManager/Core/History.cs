using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace StorageManager.Core
{
    /// <summary>One logged action (deletion, cleanup, de-bloat change) with optional undo.</summary>
    public class ActionEntry
    {
        public DateTime When;
        public string Kind;      // Recycle, Delete, Cleanup, Debloat, Uninstall, System
        public string What;      // human readable
        public string Path;      // file path or item id
        public long Size;
        public string Undo;      // undo command id (see Debloat.Undo) or empty
        public bool Undone;

        public string Serialize() => string.Join("\t", When.ToString("o"), Kind, Esc(What), Esc(Path), Size.ToString(), Esc(Undo), Undone ? "1" : "0");

        public static ActionEntry Parse(string line)
        {
            var p = line.Split('\t');
            if (p.Length < 7) return null;
            return new ActionEntry
            {
                When = DateTime.Parse(p[0], null, DateTimeStyles.RoundtripKind),
                Kind = p[1], What = Un(p[2]), Path = Un(p[3]), Size = Util.ParseLong(p[4]), Undo = Un(p[5]), Undone = p[6] == "1"
            };
        }

        static string Esc(string s) => (s ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");
        static string Un(string s) => s;
    }

    public static class ActionLog
    {
        static string FilePath => System.IO.Path.Combine(Util.DataDir, "actions.log");
        static readonly object l = new object();

        public static void Add(string kind, string what, string path, long size, string undo = "")
        {
            var e = new ActionEntry { When = DateTime.Now, Kind = kind, What = what, Path = path, Size = size, Undo = undo };
            lock (l) { try { File.AppendAllText(FilePath, e.Serialize() + Environment.NewLine, Encoding.UTF8); } catch { } }
        }

        public static List<ActionEntry> All()
        {
            lock (l)
            {
                try
                {
                    if (!File.Exists(FilePath)) return new List<ActionEntry>();
                    return File.ReadAllLines(FilePath, Encoding.UTF8).Select(ActionEntry.Parse).Where(x => x != null).ToList();
                }
                catch { return new List<ActionEntry>(); }
            }
        }

        public static void Save(List<ActionEntry> entries)
        {
            lock (l)
            {
                try
                {
                    // keep the last 5000 entries
                    if (entries.Count > 5000) entries = entries.Skip(entries.Count - 5000).ToList();
                    File.WriteAllLines(FilePath, entries.Select(e => e.Serialize()), Encoding.UTF8);
                }
                catch { }
            }
        }
    }

    public class GrowthItem
    {
        public string Path;
        public long Before, After;
        public long Delta => After - Before;
    }

    /// <summary>Keeps a compact summary (folder sizes) of each scan so later scans can show what grew.</summary>
    public static class ScanHistory
    {
        const long MinSize = 20L * 1024 * 1024;
        const int MaxDepth = 5;
        const int KeepScans = 20;

        static string Dir(string drive)
        {
            var d = System.IO.Path.Combine(Util.DataDir, "history", drive.Substring(0, 1).ToUpperInvariant());
            Directory.CreateDirectory(d);
            return d;
        }

        public static void Save(ScanResult r)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("#" + r.When.ToString("o") + "\t" + r.Root.Size + "\t" + r.DriveFree);
                Write(r.Root, 0, sb);
                var file = System.IO.Path.Combine(Dir(r.Drive), r.When.ToString("yyyyMMdd-HHmmss") + ".tsv");
                File.WriteAllText(file, sb.ToString(), Encoding.UTF8);
                var files = Directory.GetFiles(Dir(r.Drive), "*.tsv").OrderBy(f => f).ToList();
                while (files.Count > KeepScans) { File.Delete(files[0]); files.RemoveAt(0); }
            }
            catch (Exception ex) { Util.Log("history save: " + ex.Message); }
        }

        static void Write(Node n, int depth, StringBuilder sb)
        {
            if (n.Children == null) return;
            sb.Append(n.Size).Append('\t').AppendLine(n.FullPath);
            if (depth >= MaxDepth) return;
            foreach (var c in n.Children)
                if (c.Children != null && c.Size >= MinSize) Write(c, depth + 1, sb);
        }

        public class Snapshot
        {
            public DateTime When;
            public long Total, Free;
            public Dictionary<string, long> Sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        }

        public static List<string> Files(string drive)
        {
            try { return Directory.GetFiles(Dir(drive), "*.tsv").OrderBy(f => f).ToList(); } catch { return new List<string>(); }
        }

        public static Snapshot Load(string file)
        {
            var s = new Snapshot();
            foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
            {
                if (line.StartsWith("#"))
                {
                    var h = line.Substring(1).Split('\t');
                    s.When = DateTime.Parse(h[0], null, DateTimeStyles.RoundtripKind);
                    if (h.Length > 1) s.Total = Util.ParseLong(h[1]);
                    if (h.Length > 2) s.Free = Util.ParseLong(h[2]);
                    continue;
                }
                var i = line.IndexOf('\t');
                if (i > 0) s.Sizes[line.Substring(i + 1)] = Util.ParseLong(line.Substring(0, i));
            }
            return s;
        }

        /// <summary>Compares the newest scan with an earlier one. Returns the folders that best explain the change.</summary>
        public static List<GrowthItem> Compare(Snapshot older, Snapshot newer, long minDelta = 50L * 1024 * 1024)
        {
            var paths = new HashSet<string>(older.Sizes.Keys, StringComparer.OrdinalIgnoreCase);
            paths.UnionWith(newer.Sizes.Keys);
            var items = new List<GrowthItem>();
            foreach (var p in paths)
            {
                long a, b;
                older.Sizes.TryGetValue(p, out a);
                newer.Sizes.TryGetValue(p, out b);
                if (Math.Abs(b - a) >= minDelta) items.Add(new GrowthItem { Path = p, Before = a, After = b });
            }
            // Drop a folder when one child already explains most (80%) of its change, so we point at the cause.
            var result = new List<GrowthItem>();
            foreach (var it in items)
            {
                bool explained = items.Any(o => o != it && Util.IsUnder(o.Path, it.Path) && !o.Path.Equals(it.Path, StringComparison.OrdinalIgnoreCase)
                                                && Math.Sign(o.Delta) == Math.Sign(it.Delta) && Math.Abs(o.Delta) >= Math.Abs(it.Delta) * 0.8);
                if (!explained && it.Path.Count(c => c == '\\') >= 1 && it.Path.TrimEnd('\\').Length > 3) result.Add(it);
            }
            return result.OrderByDescending(x => Math.Abs(x.Delta)).Take(40).ToList();
        }
    }
}
