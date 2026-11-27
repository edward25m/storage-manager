using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;

namespace StorageManager.Core
{
    public enum HealthState { Good, Watch, ReplaceSoon, Unknown }

    public class DiskHealth
    {
        public int Number;
        public string Model = "", Media = "", Bus = "", Letters = "";
        public long Size;
        public bool External;
        public int? Temperature, Wear, PowerOnHours;
        public long? ReadErrors, WriteErrors;
        public int? Reallocated, Pending, Uncorrectable;
        public bool PredictFailure;
        public string HealthStatus = "";
        public HealthState State = HealthState.Unknown;
        public string Advice = "";
        public int? BadSectorsChange;
        public int? HealthPercent => Wear.HasValue ? Math.Max(0, 100 - Wear.Value) : (int?)null;
        public int BadSectors => (Reallocated ?? 0) + (Pending ?? 0);
    }

    /// <summary>Reads drive health from the Windows Storage provider and the drive's own SMART data.</summary>
    public static class Health
    {
        static string HistoryFile => Path.Combine(Util.DataDir, "health.txt");

        public static List<DiskHealth> Read()
        {
            var disks = new List<DiskHealth>();
            var script =
                "Get-PhysicalDisk | ForEach-Object { $r = $_ | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue; " +
                "[pscustomobject]@{ Number=$_.DeviceId; Model=$_.FriendlyName; Media=$_.MediaType; Bus=$_.BusType; Size=$_.Size; Health=$_.HealthStatus; " +
                "Temp=$r.Temperature; Wear=$r.Wear; Hours=$r.PowerOnHours; ReadErr=$r.ReadErrorsUncorrected; WriteErr=$r.WriteErrorsUncorrected } } | ConvertTo-Csv -NoTypeInformation";
            foreach (var r in Util.ParseCsv(Util.PowerShell(script)))
            {
                var d = new DiskHealth
                {
                    Number = Util.ParseInt(G(r, "Number")),
                    Model = G(r, "Model"),
                    Media = G(r, "Media") == "SSD" ? "SSD" : G(r, "Media") == "HDD" ? "Hard disk" : G(r, "Media"),
                    Bus = G(r, "Bus"),
                    Size = Util.ParseLong(G(r, "Size")),
                    HealthStatus = G(r, "Health"),
                    Temperature = N(G(r, "Temp")),
                    Wear = N(G(r, "Wear")),
                    PowerOnHours = N(G(r, "Hours")),
                    ReadErrors = NL(G(r, "ReadErr")),
                    WriteErrors = NL(G(r, "WriteErr")),
                };
                if (d.Temperature == 0) d.Temperature = null;
                d.External = d.Bus == "USB" || d.Bus == "SD";
                disks.Add(d);
            }
            ReadSmart(disks);
            ReadLetters(disks);
            var history = LoadHistory();
            foreach (var d in disks)
            {
                int prev;
                if (history.TryGetValue(d.Model + "#" + d.Number, out prev)) d.BadSectorsChange = d.BadSectors - prev;
                Judge(d);
            }
            SaveHistory(disks);
            return disks;
        }

        static string G(Dictionary<string, string> r, string k) { string v; return r.TryGetValue(k, out v) ? v : ""; }
        static int? N(string s) { int v; return int.TryParse(s, out v) ? v : (int?)null; }
        static long? NL(string s) { long v; return long.TryParse(s, out v) ? v : (long?)null; }

        /// <summary>SMART attributes (bad sectors, temperature, hours) via MSStorageDriver classes. Matched to disks by Win32_DiskDrive index.</summary>
        static void ReadSmart(List<DiskHealth> disks)
        {
            try
            {
                var pnpToIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                using (var s = new ManagementObjectSearcher("SELECT Index, PNPDeviceID FROM Win32_DiskDrive"))
                    foreach (ManagementObject o in s.Get())
                        pnpToIndex[Convert.ToString(o["PNPDeviceID"])] = Convert.ToInt32(o["Index"]);

                var scope = new ManagementScope(@"\\.\root\wmi");
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT InstanceName, PredictFailure FROM MSStorageDriver_FailurePredictStatus")))
                    foreach (ManagementObject o in s.Get())
                    {
                        var d = Match(disks, pnpToIndex, Convert.ToString(o["InstanceName"]));
                        if (d != null) d.PredictFailure = Convert.ToBoolean(o["PredictFailure"]);
                    }
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT InstanceName, VendorSpecific FROM MSStorageDriver_FailurePredictData")))
                    foreach (ManagementObject o in s.Get())
                    {
                        var d = Match(disks, pnpToIndex, Convert.ToString(o["InstanceName"]));
                        var data = o["VendorSpecific"] as byte[];
                        if (d == null || data == null) continue;
                        for (int i = 2; i + 12 <= data.Length; i += 12)
                        {
                            int id = data[i];
                            if (id == 0) continue;
                            long raw = data[i + 5] | (data[i + 6] << 8) | (data[i + 7] << 16) | ((long)data[i + 8] << 24);
                            switch (id)
                            {
                                case 5: d.Reallocated = (int)raw; break;
                                case 197: d.Pending = (int)raw; break;
                                case 198: d.Uncorrectable = (int)raw; break;
                                case 9: if (!d.PowerOnHours.HasValue) d.PowerOnHours = (int)(raw & 0xFFFFFFFF); break;
                                case 194: if (!d.Temperature.HasValue && (raw & 0xFF) > 0 && (raw & 0xFF) < 100) d.Temperature = (int)(raw & 0xFF); break;
                            }
                        }
                    }
            }
            catch (Exception ex) { Util.Log("smart: " + ex.Message); }
        }

        static DiskHealth Match(List<DiskHealth> disks, Dictionary<string, int> pnpToIndex, string instance)
        {
            if (string.IsNullOrEmpty(instance)) return null;
            foreach (var kv in pnpToIndex)
                if (instance.StartsWith(kv.Key, StringComparison.OrdinalIgnoreCase))
                    return disks.FirstOrDefault(d => d.Number == kv.Value);
            return null;
        }

        static void ReadLetters(List<DiskHealth> disks)
        {
            foreach (var de in Drives.List())
            {
                var d = disks.FirstOrDefault(x => x.Number == de.DiskNumber);
                if (d != null) d.Letters = (d.Letters.Length > 0 ? d.Letters + ", " : "") + de.Root.TrimEnd('\\');
            }
        }

        static void Judge(DiskHealth d)
        {
            bool ssd = d.Media == "SSD";
            var reasons = new List<string>();
            var state = HealthState.Good;

            if (d.PredictFailure || d.HealthStatus == "Unhealthy" || (d.Wear ?? 0) >= 90 || (d.Uncorrectable ?? 0) > 10 || d.BadSectors > 100)
            {
                state = HealthState.ReplaceSoon;
                if (d.PredictFailure) reasons.Add("The drive itself is warning that it may fail.");
                if ((d.Wear ?? 0) >= 90) reasons.Add("The SSD is close to the end of its rated life.");
                if (d.BadSectors > 100 || (d.Uncorrectable ?? 0) > 10) reasons.Add("Many damaged areas found.");
                if (d.HealthStatus == "Unhealthy" && reasons.Count == 0) reasons.Add("Windows reports the drive as unhealthy.");
                reasons.Add("Back up your files now and plan to replace it.");
            }
            else if (d.HealthStatus == "Warning" || (d.Wear ?? 0) >= 70 || d.BadSectors > 0 || (d.Uncorrectable ?? 0) > 0
                     || (d.Temperature ?? 0) > (ssd ? 70 : 55))
            {
                state = HealthState.Watch;
                if (d.BadSectors > 0) reasons.Add(d.BadSectorsChange > 0 ? "Bad sectors are growing. Back up anything important on this drive." : "A few damaged areas were found. Keep an eye on it and keep backups.");
                if ((d.Wear ?? 0) >= 70) reasons.Add("The SSD has used most of its rated life.");
                if ((d.Temperature ?? 0) > (ssd ? 70 : 55)) reasons.Add("Running hot. Make sure the laptop's vents aren't blocked.");
                if (reasons.Count == 0) reasons.Add("Windows reports a warning for this drive. Keep backups.");
            }
            else
            {
                if (d.HealthStatus == "" && !d.Wear.HasValue && !d.Temperature.HasValue && !d.PowerOnHours.HasValue && d.Reallocated == null)
                {
                    state = HealthState.Unknown;
                    reasons.Add("This drive doesn't share health data with Windows (common for USB drives).");
                }
                else reasons.Add(ssd && d.Wear.HasValue ? "Healthy. At this rate the drive should last many more years." : "Healthy. No problems found.");
            }
            d.State = state;
            d.Advice = string.Join(" ", reasons);
        }

        static Dictionary<string, int> LoadHistory()
        {
            var d = new Dictionary<string, int>();
            try
            {
                if (File.Exists(HistoryFile))
                    foreach (var l in File.ReadAllLines(HistoryFile)) { var p = l.Split('\t'); if (p.Length == 2) d[p[0]] = Util.ParseInt(p[1]); }
            }
            catch { }
            return d;
        }

        static void SaveHistory(List<DiskHealth> disks)
        {
            try
            {
                // only overwrite once a month so "growing" compares over a meaningful period
                if (File.Exists(HistoryFile) && (DateTime.Now - File.GetLastWriteTime(HistoryFile)).TotalDays < 30) return;
                File.WriteAllLines(HistoryFile, disks.Select(d => d.Model + "#" + d.Number + "\t" + d.BadSectors));
            }
            catch { }
        }

        public static string StateText(HealthState s)
        {
            switch (s)
            {
                case HealthState.Good: return "Good";
                case HealthState.Watch: return "Watch";
                case HealthState.ReplaceSoon: return "Replace soon";
                default: return "No data";
            }
        }
    }
}
