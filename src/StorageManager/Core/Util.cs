using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace StorageManager.Core
{
    public static class Util
    {
        public static string DataDir
        {
            get
            {
                var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "StorageManager");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static string Size(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes > (1L << 52)) return "?"; // impossible value, don't show nonsense
            double b = bytes;
            if (b < 1024) return bytes + " B";
            if (b < 1024 * 1024) return (b / 1024).ToString("0") + " KB";
            if (b < 1024L * 1024 * 1024) return (b / 1024 / 1024).ToString(b < 10 * 1024 * 1024 ? "0.0" : "0") + " MB";
            if (b < 1024L * 1024 * 1024 * 1024) return (b / 1024 / 1024 / 1024).ToString(b < 100L * 1024 * 1024 * 1024 ? "0.0" : "0") + " GB";
            return (b / 1024 / 1024 / 1024 / 1024).ToString("0.00") + " TB";
        }

        public static string Ago(DateTime t)
        {
            if (t == DateTime.MinValue || t.Year < 1990) return "";
            var d = DateTime.Now - t;
            if (d.TotalMinutes < 1) return "just now";
            if (d.TotalHours < 1) return (int)d.TotalMinutes + " min ago";
            if (d.TotalDays < 1) return (int)d.TotalHours + "h ago";
            if (d.TotalDays < 60) return (int)d.TotalDays + " days ago";
            if (d.TotalDays < 730) return (int)(d.TotalDays / 30) + " months ago";
            return (int)(d.TotalDays / 365) + " years ago";
        }

        public static string Hm(TimeSpan t)
        {
            return ((int)t.TotalHours) + "h" + t.Minutes.ToString("00") + "m";
        }

        public static bool IsUnder(string path, string folder)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(folder)) return false;
            var p = path.TrimEnd('\\') + "\\";
            var f = folder.TrimEnd('\\') + "\\";
            return p.StartsWith(f, StringComparison.OrdinalIgnoreCase);
        }

        public static string LongPath(string p)
        {
            if (p.StartsWith(@"\\?\")) return p;
            if (p.StartsWith(@"\\")) return @"\\?\UNC\" + p.Substring(2);
            return @"\\?\" + p;
        }

        public static string WinDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        public static string SystemDrive { get { var w = WinDir; return string.IsNullOrEmpty(w) ? "C:\\" : Path.GetPathRoot(w); } }

        public static List<string> UserProfileDirs()
        {
            var list = new List<string>();
            try
            {
                var users = Path.Combine(SystemDrive, "Users");
                foreach (var d in Directory.GetDirectories(users))
                {
                    var n = Path.GetFileName(d);
                    if (n.Equals("Public", StringComparison.OrdinalIgnoreCase) || n.Equals("Default", StringComparison.OrdinalIgnoreCase)
                        || n.Equals("Default User", StringComparison.OrdinalIgnoreCase) || n.Equals("All Users", StringComparison.OrdinalIgnoreCase)) continue;
                    if ((new DirectoryInfo(d).Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    list.Add(d);
                }
            }
            catch { }
            return list;
        }

        public static string ExePath => Process.GetCurrentProcess().MainModule.FileName;

        /// <summary>Runs a process hidden and returns stdout. Waits up to timeoutMs.</summary>
        public static string Run(string file, string args, int timeoutMs = 120000)
        {
            try
            {
                var psi = new ProcessStartInfo(file, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                };
                using (var p = Process.Start(psi))
                {
                    var sb = new StringBuilder();
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                    p.WaitForExit();
                    lock (sb) return sb.ToString();
                }
            }
            catch (Exception ex)
            {
                Log("Run failed: " + file + " " + args + " : " + ex.Message);
                return "";
            }
        }

        public static int RunExitCode(string file, string args, int timeoutMs = 300000)
        {
            try
            {
                var psi = new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true };
                using (var p = Process.Start(psi))
                {
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return -1; }
                    return p.ExitCode;
                }
            }
            catch { return -1; }
        }

        /// <summary>Runs a PowerShell script (hidden) and returns stdout.</summary>
        public static string PowerShell(string script, int timeoutMs = 180000)
        {
            var bytes = Encoding.Unicode.GetBytes("$ProgressPreference='SilentlyContinue';[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + script);
            var enc = Convert.ToBase64String(bytes);
            return Run("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + enc, timeoutMs);
        }

        /// <summary>Opens a visible console window running a command, for long system tools (DISM, defrag).</summary>
        public static void RunVisible(string command, string title)
        {
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe", "/k title " + title + " & " + command) { UseShellExecute = true });
            }
            catch (Exception ex) { Log(ex.Message); }
        }

        public static void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
        }

        public static void ShowInExplorer(string path)
        {
            try
            {
                if (Directory.Exists(path)) Process.Start("explorer.exe", "\"" + path + "\"");
                else Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch { }
        }

        static readonly object logLock = new object();
        public static void Log(string msg)
        {
            try
            {
                lock (logLock) File.AppendAllText(Path.Combine(DataDir, "app.log"), DateTime.Now.ToString("s") + " " + msg + Environment.NewLine);
            }
            catch { }
        }

        /// <summary>Splits a CSV line (PowerShell ConvertTo-Csv format).</summary>
        public static List<string> SplitCsv(string line)
        {
            var res = new List<string>();
            var sb = new StringBuilder();
            bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (q)
                {
                    if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = false; }
                    else sb.Append(c);
                }
                else
                {
                    if (c == '"') q = true;
                    else if (c == ',') { res.Add(sb.ToString()); sb.Clear(); }
                    else sb.Append(c);
                }
            }
            res.Add(sb.ToString());
            return res;
        }

        /// <summary>Parses PowerShell ConvertTo-Csv -NoTypeInformation output to dictionaries.</summary>
        public static List<Dictionary<string, string>> ParseCsv(string text)
        {
            var rows = new List<Dictionary<string, string>>();
            var lines = text.Replace("\r", "").Split('\n');
            List<string> header = null;
            foreach (var raw in lines)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                if (raw.StartsWith("#TYPE")) continue;
                var cells = SplitCsv(raw);
                if (header == null) { header = cells; continue; }
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < header.Count && i < cells.Count; i++) d[header[i]] = cells[i];
                rows.Add(d);
            }
            return rows;
        }

        public static long ParseLong(string s) { long v; return long.TryParse(s, out v) ? v : 0; }
        public static int ParseInt(string s) { int v; return int.TryParse(s, out v) ? v : 0; }
    }
}
