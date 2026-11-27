using System;
using System.IO;

namespace StorageManager.Core
{
    public enum Label { Safe, Review, System, Protected }

    public struct Verdict
    {
        public Label Label;
        public string Reason;
        public Verdict(Label l, string r) { Label = l; Reason = r; }
        public bool CanDelete => Label == Label.Safe || Label == Label.Review;
    }

    /// <summary>Decides whether a path is safe to delete, needs review, or belongs to Windows.</summary>
    public static class Classifier
    {
        static readonly string[] SafeFragments =
        {
            @"\AppData\Local\Temp", @"\Windows\Temp", @"\Windows\SoftwareDistribution\Download",
            @"\Windows\Minidump", @"\Windows\LiveKernelReports", @"\AppData\Local\CrashDumps",
            @"\Microsoft\Windows\WER\ReportArchive", @"\Microsoft\Windows\WER\ReportQueue",
            @"\AppData\Local\Microsoft\Windows\INetCache",
            @"\DeliveryOptimization\Cache",
        };

        static readonly string[] CacheLeafNames = { "Cache", "Code Cache", "GPUCache", "cache2", "ShaderCache", "GrShaderCache", "DawnCache", "CacheStorage", "Service Worker" };

        public static Verdict Classify(string path, bool isDir)
        {
            if (string.IsNullOrEmpty(path)) return new Verdict(Label.System, "");
            if (Settings.IsNeverTouch(path)) return new Verdict(Label.Protected, "On your never-touch list");

            var root = path.Length >= 2 && path[1] == ':' ? path.Substring(0, 2) + "\\" : (Path.GetPathRoot(path) ?? "");
            if (root.Length == 0) return new Verdict(Label.Review, "Your files or app data. Check before deleting.");
            var rel = path.Length > root.Length ? path.Substring(root.Length - 1) : "\\"; // starts with '\'
            var trimmed = path.TrimEnd('\\');
            var name = trimmed.Substring(trimmed.LastIndexOf('\\') + 1);
            bool sysDrive = root.Equals(Util.SystemDrive, StringComparison.OrdinalIgnoreCase);

            // Root-level system files on any drive
            if (rel.Equals(@"\pagefile.sys", StringComparison.OrdinalIgnoreCase)) return new Verdict(Label.System, "Windows virtual memory. Change it in performance settings, never delete.");
            if (rel.Equals(@"\hiberfil.sys", StringComparison.OrdinalIgnoreCase)) return new Verdict(Label.System, "Hibernation file. Turn off hibernation in Cleanup to remove it.");
            if (rel.Equals(@"\swapfile.sys", StringComparison.OrdinalIgnoreCase)) return new Verdict(Label.System, "Windows swap file.");
            if (StartsWith(rel, @"\System Volume Information")) return new Verdict(Label.System, "Restore points and drive data. Manage in Cleanup.");
            if (StartsWith(rel, @"\$Recycle.Bin")) return new Verdict(Label.System, "Recycle Bin. Empty it from Cleanup.");
            if (StartsWith(rel, @"\$")) return new Verdict(Label.System, "Hidden Windows file.");

            foreach (var f in SafeFragments)
                if (Contains(rel, f)) return new Verdict(Label.Safe, "Temporary or cache data. Windows and apps recreate it.");

            if (isDir && Array.Exists(CacheLeafNames, c => c.Equals(name, StringComparison.OrdinalIgnoreCase)) &&
                (Contains(rel, @"\AppData\Local\") || Contains(rel, @"\AppData\Roaming\")))
                return new Verdict(Label.Safe, "App cache. The app rebuilds it when needed.");

            if (Contains(rel, @"\AppData\Local\") || Contains(rel, @"\AppData\Roaming\"))
            {
                var segs = rel.Split('\\');
                for (int i = 0; i < segs.Length - (isDir ? 0 : 1); i++)
                    if (Array.Exists(CacheLeafNames, c => c != "Service Worker" && c.Equals(segs[i], StringComparison.OrdinalIgnoreCase)))
                        return new Verdict(Label.Safe, "Inside an app cache. The app rebuilds it when needed.");
            }

            if (Contains(rel, @"\AppData\Local\Microsoft\Windows\Explorer\") && name.StartsWith("thumbcache_", StringComparison.OrdinalIgnoreCase))
                return new Verdict(Label.Safe, "Thumbnail cache. Rebuilt automatically.");

            if (sysDrive)
            {
                if (StartsWith(rel, @"\Windows.old")) return new Verdict(Label.Review, "Previous Windows version. Remove it from Cleanup once you're sure you won't roll back.");
                if (StartsWith(rel, @"\Windows")) return new Verdict(Label.System, "Part of Windows.");
                if (StartsWith(rel, @"\Program Files") || StartsWith(rel, @"\Program Files (x86)")) return new Verdict(Label.System, "Installed program. Remove it from the Apps tab, not by deleting files.");
                if (StartsWith(rel, @"\ProgramData\Microsoft")) return new Verdict(Label.System, "Windows data.");
                if (StartsWith(rel, @"\Recovery") || StartsWith(rel, @"\Boot") || rel.Equals(@"\bootmgr", StringComparison.OrdinalIgnoreCase))
                    return new Verdict(Label.System, "Needed to start or repair Windows.");
                if (StartsWith(rel, @"\Users") && (name.StartsWith("NTUSER", StringComparison.OrdinalIgnoreCase) || name.StartsWith("UsrClass", StringComparison.OrdinalIgnoreCase)))
                    return new Verdict(Label.System, "User profile registry.");
                if (Contains(rel, @"\AppData\Local\Packages\") && !isDir) return new Verdict(Label.Review, "Store app data.");
                if (StartsWith(rel, @"\Users") && rel.Split('\\').Length <= 3) return new Verdict(Label.Review, "A user's whole profile folder.");
            }

            if (!isDir)
            {
                var dot = name.LastIndexOf('.');
                var ext = dot >= 0 ? name.Substring(dot).ToLowerInvariant() : "";
                if (ext == ".sys" || ext == ".dll" && sysDrive && StartsWith(rel, @"\Windows")) return new Verdict(Label.System, "System file.");
                if (ext == ".dmp") return new Verdict(Label.Safe, "Crash dump. Only useful for debugging.");
                if (ext == ".tmp") return new Verdict(Label.Safe, "Temporary file.");
            }

            return new Verdict(Label.Review, "Your files or app data. Check before deleting.");
        }

        static bool StartsWith(string rel, string prefix) =>
            rel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && (rel.Length == prefix.Length || rel[prefix.Length] == '\\' || prefix.EndsWith("\\") || prefix == @"\$");

        static bool Contains(string rel, string frag) => rel.IndexOf(frag, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
