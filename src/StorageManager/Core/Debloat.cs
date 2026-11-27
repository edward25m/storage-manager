using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using Microsoft.Win32;

namespace StorageManager.Core
{
    public enum DebloatLevel { Light, Thorough, Manual }
    public enum DebloatKind { Appx, Win32, Startup, Tweak, Service }

    public class DebloatItem
    {
        public string Id, Group, Name, Desc;
        public DebloatKind Kind;
        public DebloatLevel Level;      // Light = ticked by Light and Thorough; Thorough = only Thorough; Manual = never auto-ticked
        public bool Protected;          // shown greyed, can't be ticked
        public bool Applied;            // already removed/disabled
        public bool Checked;
        public string Status = "";
        public long Size;
        // kind-specific data
        public string AppxName, AppxFamily;
        public InstalledApp App;
        public string StartupApprovedKey, StartupValueName; public RegistryHive StartupHive;
        public (RegistryHive hive, string key, string name, int value)[] RegValues;
        public string ServiceName; public string ServiceTarget; // "disabled" or "demand"
    }

    public static class Debloat
    {
        // ---------- Known Store apps ----------
        static readonly (string pattern, string name, DebloatLevel level, string group)[] KnownAppx =
        {
            ("king.com.CandyCrush*", "Candy Crush games", DebloatLevel.Light, "Preinstalled apps"),
            ("king.com.*", "King games", DebloatLevel.Light, "Preinstalled apps"),
            ("Microsoft.MicrosoftSolitaireCollection", "Solitaire Collection", DebloatLevel.Light, "Preinstalled apps"),
            ("Microsoft.BingNews", "News", DebloatLevel.Light, "Preinstalled apps"),
            ("Microsoft.GetHelp", "Get Help", DebloatLevel.Light, "Preinstalled apps"),
            ("Microsoft.Getstarted", "Tips", DebloatLevel.Light, "Preinstalled apps"),
            ("Microsoft.MicrosoftOfficeHub", "Office hub (ads for Microsoft 365)", DebloatLevel.Light, "Preinstalled apps"),
            ("Microsoft.WindowsFeedbackHub", "Feedback Hub", DebloatLevel.Light, "Preinstalled apps"),
            ("Microsoft.MixedReality.Portal", "Mixed Reality Portal", DebloatLevel.Light, "Preinstalled apps"),
            ("Microsoft.SkypeApp", "Skype", DebloatLevel.Light, "Preinstalled apps"),
            ("Microsoft.People", "People", DebloatLevel.Light, "Preinstalled apps"),
            ("Microsoft.WindowsMaps", "Maps", DebloatLevel.Light, "Preinstalled apps"),
            ("Microsoft.549981C3F5F10", "Cortana", DebloatLevel.Light, "Preinstalled apps"),
            ("Microsoft.Microsoft3DViewer", "3D Viewer", DebloatLevel.Light, "Preinstalled apps"),
            ("Microsoft.Print3D", "Print 3D", DebloatLevel.Light, "Preinstalled apps"),
            ("Microsoft.Wallet", "Wallet", DebloatLevel.Light, "Preinstalled apps"),
            ("*Disney*", "Disney+ (promo)", DebloatLevel.Light, "Preinstalled apps"),
            ("*Facebook*", "Facebook (promo)", DebloatLevel.Light, "Preinstalled apps"),
            ("*Instagram*", "Instagram (promo)", DebloatLevel.Light, "Preinstalled apps"),
            ("*TikTok*", "TikTok (promo)", DebloatLevel.Light, "Preinstalled apps"),
            ("*Netflix*", "Netflix (promo)", DebloatLevel.Light, "Preinstalled apps"),
            ("*PrimeVideo*", "Prime Video (promo)", DebloatLevel.Light, "Preinstalled apps"),
            ("*LinkedIn*", "LinkedIn (promo)", DebloatLevel.Light, "Preinstalled apps"),
            ("Clipchamp.Clipchamp", "Clipchamp video editor", DebloatLevel.Thorough, "Preinstalled apps"),
            ("Microsoft.BingWeather", "Weather", DebloatLevel.Thorough, "Preinstalled apps"),
            ("Microsoft.BingSearch", "Bing Search", DebloatLevel.Thorough, "Preinstalled apps"),
            ("Microsoft.ZuneVideo", "Movies & TV", DebloatLevel.Thorough, "Preinstalled apps"),
            ("Microsoft.Todos", "Microsoft To Do", DebloatLevel.Thorough, "Preinstalled apps"),
            ("Microsoft.PowerAutomateDesktop", "Power Automate", DebloatLevel.Thorough, "Preinstalled apps"),
            ("Microsoft.Windows.DevHome", "Dev Home", DebloatLevel.Thorough, "Preinstalled apps"),
            ("MicrosoftTeams", "Teams (personal chat, old)", DebloatLevel.Thorough, "Preinstalled apps"),
            ("Microsoft.YourPhone", "Phone Link", DebloatLevel.Thorough, "Preinstalled apps"),
            ("SpotifyAB.SpotifyMusic", "Spotify", DebloatLevel.Manual, "Preinstalled apps"),
            ("Microsoft.XboxApp", "Xbox Console Companion", DebloatLevel.Thorough, "Xbox apps"),
            ("Microsoft.GamingApp", "Xbox app", DebloatLevel.Thorough, "Xbox apps"),
            ("Microsoft.XboxGamingOverlay", "Xbox Game Bar (also records game clips)", DebloatLevel.Manual, "Xbox apps"),
            ("Microsoft.XboxGameOverlay", "Xbox Game Overlay", DebloatLevel.Thorough, "Xbox apps"),
            ("Microsoft.XboxSpeechToTextOverlay", "Xbox speech overlay", DebloatLevel.Thorough, "Xbox apps"),
            ("Microsoft.Xbox.TCUI", "Xbox TCUI (some games need it)", DebloatLevel.Manual, "Xbox apps"),
            ("Microsoft.XboxIdentityProvider", "Xbox sign-in (some games need it)", DebloatLevel.Manual, "Xbox apps"),
            ("Microsoft.Copilot", "Copilot app", DebloatLevel.Thorough, "Background extras"),
            ("Microsoft.Windows.Ai.Copilot.Provider", "Copilot provider", DebloatLevel.Thorough, "Background extras"),
            ("MicrosoftWindows.Client.WebExperience", "Widgets (news and weather board)", DebloatLevel.Thorough, "Background extras"),
        };

        static readonly (string pattern, string name)[] ProtectedAppx =
        {
            ("Microsoft.WindowsStore", "Microsoft Store"), ("Microsoft.DesktopAppInstaller", "App Installer (winget)"),
            ("Microsoft.SecHealthUI", "Windows Security"), ("Microsoft.Windows.Photos", "Photos"),
            ("Microsoft.WindowsCalculator", "Calculator"), ("Microsoft.WindowsNotepad", "Notepad"),
            ("Microsoft.Paint", "Paint"), ("Microsoft.ScreenSketch", "Snipping Tool"),
            ("Microsoft.WindowsTerminal", "Terminal"), ("Microsoft.StorePurchaseApp", "Store purchases"),
            ("Microsoft.VCLibs*", "Visual C++ runtime"), ("Microsoft.UI.Xaml*", "Windows UI runtime"), ("Microsoft.NET.*", ".NET runtime"),
        };

        static readonly string[] ManufacturerAppxPrefixes = { "E046963F.", "AD2F1837.", "DellInc.", "B9ECED6F.", "AcerIncorporated.", "9426MICRO-STAR", "RealtekSemiconductorCorp.", "SynapticsIncorporated.", "ELANMicroelectronicsCorpo." };
        static readonly string[] ManufacturerPublishers = { "Lenovo", "HP Inc", "Hewlett", "Dell", "ASUS", "ASUSTeK", "Acer", "Micro-Star", "MSI" };

        // ---------- Startup ----------
        static readonly string[] StartupLight = { "Spotify", "Discord", "Steam", "EpicGamesLauncher", "MicrosoftEdgeAutoLaunch", "Skype", "com.squirrel.Teams", "Zoom", "uTorrent", "BitTorrent", "CCleaner", "Opera Browser Assistant", "Cortana", "iTunesHelper", "AdobeAAMUpdater", "Adobe Creative Cloud", "EADM", "Origin", "Ubisoft", "GalaxyClient", "WhatsApp" };
        static readonly string[] StartupKeep = { "SecurityHealth", "Windows Defender", "RtkAud", "Realtek", "Synaptics", "ETDCtrl", "Elan", "igfx", "Intel", "NVIDIA", "AMD", "Radeon", "Lenovo", "Dolby", "Waves", "ctfmon" };

        // ---------- Registry tweaks ----------
        const RegistryHive CU = RegistryHive.CurrentUser, LM = RegistryHive.LocalMachine;
        const string CDM = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        const string ADV = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        static List<DebloatItem> Tweaks()
        {
            var l = new List<DebloatItem>();
            DebloatItem T(string id, string group, string name, string desc, DebloatLevel lvl, params (RegistryHive, string, string, int)[] vals)
            {
                var it = new DebloatItem { Id = "tweak:" + id, Group = group, Name = name, Desc = desc, Kind = DebloatKind.Tweak, Level = lvl, RegValues = vals };
                l.Add(it);
                return it;
            }
            T("startrec", "Ads and suggestions", "Start menu app suggestions", "Stops Windows promoting apps in Start.", DebloatLevel.Light,
                (CU, CDM, "SystemPaneSuggestionsEnabled", 0), (CU, CDM, "SubscribedContent-338388Enabled", 0), (CU, ADV, "Start_IrisRecommendations", 0));
            T("lockscreen", "Ads and suggestions", "Lock screen tips and ads", "Removes fun facts and tips on the lock screen.", DebloatLevel.Light,
                (CU, CDM, "RotatingLockScreenOverlayEnabled", 0), (CU, CDM, "SubscribedContent-338387Enabled", 0));
            T("tips", "Ads and suggestions", "Tips and suggestion pop-ups", "Stops \"get tips and suggestions\" notifications.", DebloatLevel.Light,
                (CU, CDM, "SubscribedContent-338389Enabled", 0), (CU, CDM, "SoftLandingEnabled", 0));
            T("settingsads", "Ads and suggestions", "Suggestions in Settings", "Removes suggested content inside the Settings app.", DebloatLevel.Light,
                (CU, CDM, "SubscribedContent-338393Enabled", 0), (CU, CDM, "SubscribedContent-353694Enabled", 0), (CU, CDM, "SubscribedContent-353696Enabled", 0));
            T("silentapps", "Ads and suggestions", "Automatic installs of promoted apps", "Stops Windows quietly installing games and promo apps.", DebloatLevel.Light,
                (CU, CDM, "SilentInstalledAppsEnabled", 0), (CU, CDM, "OemPreInstalledAppsEnabled", 0), (CU, CDM, "PreInstalledAppsEnabled", 0), (CU, CDM, "ContentDeliveryAllowed", 0));
            T("explorerads", "Ads and suggestions", "Ads in File Explorer", "Hides OneDrive and Microsoft 365 promotions in File Explorer.", DebloatLevel.Light,
                (CU, ADV, "ShowSyncProviderNotifications", 0));
            T("scoobe", "Ads and suggestions", "\"Finish setting up your PC\" screens", "Stops the full-screen nag after updates.", DebloatLevel.Light,
                (CU, @"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0));
            T("adid", "Ads and suggestions", "Advertising ID", "Stops apps using an ID to show you personalised ads.", DebloatLevel.Light,
                (CU, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0));
            T("tailored", "Ads and suggestions", "Tailored experiences", "Stops Microsoft using your diagnostic data for tips and ads.", DebloatLevel.Light,
                (CU, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0));

            T("widgets", "Background extras", "Widgets board", "Turns off the news and weather board on the taskbar.", DebloatLevel.Thorough,
                (LM, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0));
            T("copilot", "Background extras", "Copilot in Windows", "Turns off the built-in Copilot sidebar.", DebloatLevel.Thorough,
                (CU, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1), (LM, @"SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1));
            T("bingsearch", "Background extras", "Web results in Start search", "Start search shows only your PC's results, not Bing.", DebloatLevel.Thorough,
                (CU, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1));
            T("telemetry", "Background extras", "Optional diagnostic data", "Sends Microsoft only the required minimum.", DebloatLevel.Thorough,
                (LM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1), (LM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry", 1));
            T("activity", "Background extras", "Activity history", "Stops Windows recording which apps and files you used.", DebloatLevel.Thorough,
                (LM, @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0), (LM, @"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0));
            return l;
        }

        static readonly (string svc, string name, string desc, string target)[] Services =
        {
            ("DiagTrack", "Connected User Experiences and Telemetry", "Sends usage data to Microsoft.", "disabled"),
            ("dmwappushservice", "Device management push service", "Only used by company-managed PCs.", "disabled"),
            ("MapsBroker", "Downloaded maps manager", "Only needed for offline maps.", "disabled"),
            ("RetailDemo", "Retail demo service", "Only for shop display PCs.", "disabled"),
            ("Fax", "Fax", "Sends and receives faxes.", "disabled"),
            ("WMPNetworkSvc", "Windows Media Player sharing", "Shares media libraries over the network.", "disabled"),
        };

        // ---------- Building the list ----------
        public static List<DebloatItem> Build()
        {
            var items = new List<DebloatItem>();

            // Store apps
            var installed = new List<(string name, string family)>();
            var csv = Util.PowerShell("Get-AppxPackage -AllUsers | Select-Object Name,PackageFamilyName -Unique | ConvertTo-Csv -NoTypeInformation");
            foreach (var r in Util.ParseCsv(csv))
            {
                string n, f;
                r.TryGetValue("Name", out n); r.TryGetValue("PackageFamilyName", out f);
                if (!string.IsNullOrEmpty(n) && !installed.Any(x => x.name == n)) installed.Add((n, f));
            }
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in KnownAppx)
            {
                foreach (var a in installed.Where(a => Like(a.name, k.pattern) && !used.Contains(a.name)))
                {
                    used.Add(a.name);
                    items.Add(new DebloatItem
                    {
                        Id = "appx:" + a.name, Group = k.group, Name = k.name, Desc = a.name, Kind = DebloatKind.Appx, Level = k.level,
                        AppxName = a.name, AppxFamily = a.family, Status = "Installed",
                    });
                }
            }
            foreach (var a in installed.Where(a => ManufacturerAppxPrefixes.Any(p => a.name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) && !used.Contains(a.name)))
            {
                used.Add(a.name);
                var friendly = a.name.Substring(a.name.IndexOf('.') + 1);
                items.Add(new DebloatItem
                {
                    Id = "appx:" + a.name, Group = "Manufacturer apps", Name = friendly, Desc = "May control battery, keyboard keys or drivers. Check before removing.",
                    Kind = DebloatKind.Appx, Level = DebloatLevel.Manual, AppxName = a.name, AppxFamily = a.family, Status = "Installed",
                });
            }
            // Manufacturer desktop programs
            try
            {
                foreach (var app in Apps.List().Where(x => ManufacturerPublishers.Any(p => x.Publisher.StartsWith(p, StringComparison.OrdinalIgnoreCase))))
                {
                    items.Add(new DebloatItem
                    {
                        Id = "win32:" + app.Name, Group = "Manufacturer apps", Name = app.Name, Desc = "May control battery, keyboard keys or drivers. Its own uninstaller will open.",
                        Kind = DebloatKind.Win32, Level = DebloatLevel.Manual, App = app, Size = app.Size, Status = "Installed",
                    });
                }
            }
            catch { }
            // Protected (shown greyed)
            foreach (var p in ProtectedAppx)
                foreach (var a in installed.Where(a => Like(a.name, p.pattern)).Take(1))
                    items.Add(new DebloatItem { Id = "prot:" + a.name, Group = "Always kept", Name = p.name, Desc = "Needed by Windows. Never removed.", Kind = DebloatKind.Appx, Protected = true, Status = "Kept" });

            // Startup
            items.AddRange(StartupItems());

            // Tweaks
            foreach (var t in Tweaks())
            {
                t.Applied = t.RegValues.All(v => ReadDword(v.hive, v.key, v.name) == v.value);
                t.Status = t.Applied ? "Already off" : "On";
                items.Add(t);
            }

            // Services
            foreach (var s in Services)
            {
                int start = ServiceStart(s.svc);
                if (start < 0) continue;
                var it = new DebloatItem
                {
                    Id = "svc:" + s.svc, Group = "Background services", Name = s.name, Desc = s.desc, Kind = DebloatKind.Service, Level = DebloatLevel.Thorough,
                    ServiceName = s.svc, ServiceTarget = s.target,
                };
                it.Applied = start == 4;
                it.Status = it.Applied ? "Already off" : (start == 2 ? "Starts automatically" : "Starts when needed");
                items.Add(it);
            }
            return items;
        }

        static bool Like(string s, string pattern)
        {
            if (pattern.StartsWith("*") && pattern.EndsWith("*")) return s.IndexOf(pattern.Trim('*'), StringComparison.OrdinalIgnoreCase) >= 0;
            if (pattern.EndsWith("*")) return s.StartsWith(pattern.TrimEnd('*'), StringComparison.OrdinalIgnoreCase);
            return s.Equals(pattern, StringComparison.OrdinalIgnoreCase);
        }

        static IEnumerable<DebloatItem> StartupItems()
        {
            var sources = new List<(RegistryHive hive, RegistryView view, string runKey, string approved)>
            {
                (CU, RegistryView.Default, @"Software\Microsoft\Windows\CurrentVersion\Run", @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"),
                (LM, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"),
                (LM, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32"),
            };
            var list = new List<DebloatItem>();
            foreach (var src in sources)
            {
                try
                {
                    using (var b = RegistryKey.OpenBaseKey(src.hive, src.view))
                    using (var k = b.OpenSubKey(src.runKey))
                    {
                        if (k == null) continue;
                        foreach (var name in k.GetValueNames())
                        {
                            if (string.IsNullOrEmpty(name)) continue;
                            var cmd = Convert.ToString(k.GetValue(name));
                            list.Add(MakeStartup(name, cmd, src.hive, src.approved));
                        }
                    }
                }
                catch { }
            }
            var folders = new List<(string dir, RegistryHive hive)>
            {
                (Environment.GetFolderPath(Environment.SpecialFolder.Startup), CU),
                (Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), LM),
            };
            foreach (var f in folders)
            {
                try
                {
                    foreach (var file in Directory.GetFiles(f.dir))
                    {
                        var n = Path.GetFileName(file);
                        if (n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                        list.Add(MakeStartup(n, file, f.hive, (f.hive == CU ? @"Software" : @"SOFTWARE") + @"\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder"));
                    }
                }
                catch { }
            }
            return list;
        }

        static DebloatItem MakeStartup(string name, string cmd, RegistryHive hive, string approvedKey)
        {
            var it = new DebloatItem
            {
                Id = "startup:" + hive + ":" + approvedKey + ":" + name, Group = "Startup programs", Name = name, Desc = cmd, Kind = DebloatKind.Startup,
                StartupHive = hive, StartupApprovedKey = approvedKey, StartupValueName = name, Level = DebloatLevel.Manual,
            };
            var text = name + " " + cmd;
            if (StartupKeep.Any(k => text.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)) { it.Level = DebloatLevel.Manual; it.Desc = "Recommended to keep (drivers, sound, touchpad or security). " + cmd; }
            else if (StartupLight.Any(k => text.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)) it.Level = DebloatLevel.Light;
            var data = ReadBinary(hive, approvedKey, name);
            it.Applied = data != null && data.Length > 0 && (data[0] & 1) == 1;
            it.Status = it.Applied ? "Already off" : "Starts with Windows";
            return it;
        }

        // ---------- Applying ----------
        public static bool CreateRestorePoint(string description)
        {
            try
            {
                SetDword(LM, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "SystemRestorePointCreationFrequency", 0);
                var cls = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null);
                var inParams = cls.GetMethodParameters("CreateRestorePoint");
                inParams["Description"] = description;
                inParams["RestorePointType"] = 12; // MODIFY_SETTINGS
                inParams["EventType"] = 100;       // BEGIN_SYSTEM_CHANGE
                var outParams = cls.InvokeMethod("CreateRestorePoint", inParams, null);
                return Convert.ToInt32(outParams["ReturnValue"]) == 0;
            }
            catch (Exception ex) { Util.Log("restore point: " + ex.Message); return false; }
        }

        /// <summary>Applies a set of items. Store apps are removed together in one PowerShell call. Returns a list of failures.</summary>
        public static List<string> Apply(List<DebloatItem> items, Action<string> status)
        {
            var failed = new List<string>();
            var appx = items.Where(i => i.Kind == DebloatKind.Appx && !i.Protected).ToList();
            if (appx.Count > 0)
            {
                status("Removing " + appx.Count + " apps...");
                var script = string.Join(";", appx.Select(a =>
                    "Get-AppxPackage -AllUsers -Name '" + a.AppxName + "' | Remove-AppxPackage -AllUsers -ErrorAction SilentlyContinue;" +
                    "Get-AppxProvisionedPackage -Online | Where-Object DisplayName -eq '" + a.AppxName + "' | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Out-Null"));
                script += ";Get-AppxPackage -AllUsers | Select-Object -ExpandProperty Name";
                var left = Util.PowerShell(script, 900000).Replace("\r", "").Split('\n');
                foreach (var a in appx)
                {
                    if (left.Any(n => n.Trim().Equals(a.AppxName, StringComparison.OrdinalIgnoreCase))) failed.Add(a.Name);
                    else ActionLog.Add("Debloat", "Removed app: " + a.Name, a.AppxName, 0, "appx|" + a.AppxFamily + "|" + a.AppxName);
                }
            }
            foreach (var it in items.Where(i => i.Kind != DebloatKind.Appx))
            {
                status("Changing: " + it.Name);
                try
                {
                    switch (it.Kind)
                    {
                        case DebloatKind.Tweak:
                            var undo = new List<string>();
                            foreach (var v in it.RegValues)
                            {
                                var old = ReadDword(v.hive, v.key, v.name);
                                undo.Add("reg|" + v.hive + "|" + v.key + "|" + v.name + "|" + (old.HasValue ? old.Value.ToString() : "none"));
                                SetDword(v.hive, v.key, v.name, v.value);
                            }
                            ActionLog.Add("Debloat", "Turned off: " + it.Name, it.Id, 0, string.Join(";;", undo));
                            break;
                        case DebloatKind.Startup:
                            var oldData = ReadBinary(it.StartupHive, it.StartupApprovedKey, it.StartupValueName);
                            var data = new byte[12];
                            data[0] = 3;
                            BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
                            SetBinary(it.StartupHive, it.StartupApprovedKey, it.StartupValueName, data);
                            ActionLog.Add("Debloat", "Stopped from starting with Windows: " + it.Name, it.Id, 0,
                                "startup|" + it.StartupHive + "|" + it.StartupApprovedKey + "|" + it.StartupValueName + "|" + (oldData == null ? "none" : BitConverter.ToString(oldData)));
                            break;
                        case DebloatKind.Service:
                            int prev = ServiceStart(it.ServiceName);
                            int delayed = ReadDword(LM, @"SYSTEM\CurrentControlSet\Services\" + it.ServiceName, "DelayedAutostart") ?? 0;
                            Util.Run("sc.exe", "stop " + it.ServiceName, 60000);
                            Util.Run("sc.exe", "config " + it.ServiceName + " start= " + it.ServiceTarget, 60000);
                            ActionLog.Add("Debloat", "Turned off service: " + it.Name, it.ServiceName, 0, "svc|" + it.ServiceName + "|" + prev + "|" + delayed);
                            break;
                        case DebloatKind.Win32:
                            if (!Apps.Uninstall(it.App)) failed.Add(it.Name);
                            break;
                    }
                }
                catch (Exception ex) { failed.Add(it.Name); Util.Log("debloat " + it.Id + ": " + ex.Message); }
            }
            return failed;
        }

        /// <summary>Reverses a logged change. Returns a message for the user.</summary>
        public static string Undo(string undo)
        {
            if (string.IsNullOrEmpty(undo)) return "This change can't be undone automatically.";
            try
            {
                if (undo == "hibernate-on") { Util.Run("powercfg.exe", "/h on"); return "Hibernation is back on."; }
                var parts = undo.Split('|');
                switch (parts[0])
                {
                    case "appx":
                        Util.Open("ms-windows-store://pdp/?PFN=" + parts[1]);
                        return "The Microsoft Store page opened. Click Get or Install to bring the app back.";
                    case "reg":
                        foreach (var u in undo.Split(new[] { ";;" }, StringSplitOptions.None))
                        {
                            var p = u.Split('|');
                            var hive = (RegistryHive)Enum.Parse(typeof(RegistryHive), p[1]);
                            if (p[4] == "none") DeleteValue(hive, p[2], p[3]);
                            else SetDword(hive, p[2], p[3], int.Parse(p[4]));
                        }
                        return "Setting restored. Some changes show after you sign out and back in.";
                    case "startup":
                        {
                            var hive = (RegistryHive)Enum.Parse(typeof(RegistryHive), parts[1]);
                            if (parts[4] == "none") DeleteBinaryValue(hive, parts[2], parts[3]);
                            else SetBinary(hive, parts[2], parts[3], parts[4].Split('-').Select(h => Convert.ToByte(h, 16)).ToArray());
                            return "It will start with Windows again.";
                        }
                    case "svc":
                        {
                            int start = int.Parse(parts[2]);
                            string mode = start == 2 ? (parts.Length > 3 && parts[3] == "1" ? "delayed-auto" : "auto") : start == 3 ? "demand" : start == 4 ? "disabled" : "demand";
                            Util.Run("sc.exe", "config " + parts[1] + " start= " + mode, 60000);
                            if (start == 2) Util.Run("sc.exe", "start " + parts[1], 60000);
                            return "Service restored.";
                        }
                }
            }
            catch (Exception ex) { return "Couldn't undo: " + ex.Message; }
            return "This change can't be undone automatically.";
        }

        /// <summary>Apps you removed that a Windows update installed again.</summary>
        public static List<(string name, string appx)> CameBack()
        {
            var removed = ActionLog.All().Where(e => e.Kind == "Debloat" && !e.Undone && e.Undo != null && e.Undo.StartsWith("appx|"))
                .Select(e => (name: e.What.Replace("Removed app: ", ""), appx: e.Path)).GroupBy(x => x.appx).Select(g => g.Last()).ToList();
            if (removed.Count == 0) return new List<(string, string)>();
            var names = Util.PowerShell("Get-AppxPackage -AllUsers | Select-Object -ExpandProperty Name").Replace("\r", "").Split('\n').Select(s => s.Trim()).ToList();
            return removed.Where(r => names.Any(n => n.Equals(r.appx, StringComparison.OrdinalIgnoreCase))).ToList();
        }

        public static List<string> ReRemove(List<string> appxNames)
        {
            var items = appxNames.Select(n => new DebloatItem { Kind = DebloatKind.Appx, AppxName = n, Name = n, AppxFamily = "" }).ToList();
            return Apply(items, s => { });
        }

        // ---------- Registry helpers (64-bit view) ----------
        static RegistryKey Base(RegistryHive h) => RegistryKey.OpenBaseKey(h, h == LM ? RegistryView.Registry64 : RegistryView.Default);

        public static int? ReadDword(RegistryHive h, string key, string name)
        {
            try { using (var b = Base(h)) using (var k = b.OpenSubKey(key)) { var v = k?.GetValue(name); if (v == null) return null; return Convert.ToInt32(v); } }
            catch { return null; }
        }

        static void SetDword(RegistryHive h, string key, string name, int value)
        {
            using (var b = Base(h)) using (var k = b.CreateSubKey(key)) k.SetValue(name, value, RegistryValueKind.DWord);
        }

        static void DeleteValue(RegistryHive h, string key, string name)
        {
            try { using (var b = Base(h)) using (var k = b.OpenSubKey(key, true)) k?.DeleteValue(name, false); } catch { }
        }

        static byte[] ReadBinary(RegistryHive h, string key, string name)
        {
            try { using (var b = Base(h)) using (var k = b.OpenSubKey(key)) return k?.GetValue(name) as byte[]; } catch { return null; }
        }

        static void SetBinary(RegistryHive h, string key, string name, byte[] data)
        {
            using (var b = Base(h)) using (var k = b.CreateSubKey(key)) k.SetValue(name, data, RegistryValueKind.Binary);
        }

        static void DeleteBinaryValue(RegistryHive h, string key, string name) => DeleteValue(h, key, name);

        static int ServiceStart(string svc)
        {
            return ReadDword(LM, @"SYSTEM\CurrentControlSet\Services\" + svc, "Start") ?? -1;
        }
    }
}
