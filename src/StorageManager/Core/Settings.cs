using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StorageManager.Core
{
    /// <summary>Simple key=value settings stored in ProgramData. Never-touch folders stored one per line.</summary>
    public static class Settings
    {
        static string FilePath => Path.Combine(Util.DataDir, "settings.txt");
        static string ProtectedPath => Path.Combine(Util.DataDir, "never-touch.txt");
        static Dictionary<string, string> values;

        static void Load()
        {
            if (values != null) return;
            values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(FilePath))
                    foreach (var l in File.ReadAllLines(FilePath))
                    {
                        var i = l.IndexOf('=');
                        if (i > 0) values[l.Substring(0, i)] = l.Substring(i + 1);
                    }
            }
            catch { }
        }

        public static string Get(string key, string def = "")
        {
            lock (typeof(Settings)) { Load(); string v; return values.TryGetValue(key, out v) ? v : def; }
        }

        public static void Set(string key, string value)
        {
            lock (typeof(Settings))
            {
                Load();
                values[key] = value;
                try { File.WriteAllLines(FilePath, values.Select(kv => kv.Key + "=" + kv.Value)); } catch { }
            }
        }

        public static bool GetBool(string key, bool def) { var v = Get(key, def ? "1" : "0"); return v == "1"; }
        public static void SetBool(string key, bool v) { Set(key, v ? "1" : "0"); }
        public static int GetInt(string key, int def) { int v; return int.TryParse(Get(key, def.ToString()), out v) ? v : def; }

        static List<string> protectedCache;
        public static List<string> NeverTouch
        {
            get
            {
                lock (typeof(Settings))
                {
                    if (protectedCache == null)
                    {
                        protectedCache = new List<string>();
                        try { if (File.Exists(ProtectedPath)) protectedCache = File.ReadAllLines(ProtectedPath).Where(l => l.Trim().Length > 0).Select(l => l.Trim()).ToList(); } catch { }
                    }
                    return new List<string>(protectedCache);
                }
            }
        }

        public static void AddNeverTouch(string path)
        {
            lock (typeof(Settings))
            {
                var l = NeverTouch;
                if (!l.Any(x => x.Equals(path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) l.Add(path.TrimEnd('\\'));
                protectedCache = l;
                try { File.WriteAllLines(ProtectedPath, l); } catch { }
            }
        }

        public static void RemoveNeverTouch(string path)
        {
            lock (typeof(Settings))
            {
                var l = NeverTouch.Where(x => !x.Equals(path, StringComparison.OrdinalIgnoreCase)).ToList();
                protectedCache = l;
                try { File.WriteAllLines(ProtectedPath, l); } catch { }
            }
        }

        public static bool IsNeverTouch(string path)
        {
            foreach (var p in NeverTouch) if (Util.IsUnder(path, p)) return true;
            return false;
        }
    }
}
