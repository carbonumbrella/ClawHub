using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;

namespace ClawHub
{
    internal enum HibernateMenuState { Hidden, Shown, Blocked }

    public enum SleepProfile
    {
        Portable,
        HibernateOnly,
        SleepEverywhere,
        Custom
    }

    public sealed class SleepSettings
    {
        public int AcSleepSec { get; set; }
        public int DcSleepSec { get; set; } = 600;
        public int AcHibSec { get; set; }
        public int DcHibSec { get; set; } = 10800;
        public int ButtonAction { get; set; } = 1; // 1 = Sleep, 2 = Hibernate
        public int Connectivity { get; set; } // 0 = Off, 1 = On, 2 = Windows
        public int RtcWake { get; set; } // 0 = Off, 1 = On, 2 = Important
        public int HybridSleep { get; set; } // 0 = Off, 1 = On

        // Missing battery values in older configuration files inherit the shared setting.
        public int? BatteryButtonAction { get; set; }
        public int? BatteryConnectivity { get; set; }
        public int? BatteryRtcWake { get; set; }
        public int? BatteryHybridSleep { get; set; }

        public SleepSettings Clone() => (SleepSettings)MemberwiseClone();

        public bool Matches(SleepSettings other) =>
            AcSleepSec == other.AcSleepSec &&
            DcSleepSec == other.DcSleepSec &&
            AcHibSec == other.AcHibSec &&
            DcHibSec == other.DcHibSec &&
            (BatteryButtonAction ?? ButtonAction) == (other.BatteryButtonAction ?? other.ButtonAction) &&
            ButtonAction == other.ButtonAction &&
            (BatteryConnectivity ?? Connectivity) == (other.BatteryConnectivity ?? other.Connectivity) &&
            Connectivity == other.Connectivity &&
            (BatteryRtcWake ?? RtcWake) == (other.BatteryRtcWake ?? other.RtcWake) &&
            RtcWake == other.RtcWake &&
            (BatteryHybridSleep ?? HybridSleep) == (other.BatteryHybridSleep ?? other.HybridSleep) &&
            HybridSleep == other.HybridSleep;
    }

    public sealed class PendingWakeOp
    {
        public bool Enable { get; set; }
        public string ResultPath { get; set; } = "";
        public string ScriptPath { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        public List<WakeSourceItem> Items { get; set; } = new List<WakeSourceItem>();
    }

    public sealed class AppConfig
    {
        public string Language { get; set; } = "auto";
        public SleepSettings Settings { get; set; } = SleepEngine.Preset(SleepProfile.Portable);
        public List<string> IgnoredWakeSources { get; set; } = new List<string>();
        public List<WakeSourceItem> DisabledWakeSources { get; set; } = new List<WakeSourceItem>();
        public List<PendingWakeOp> PendingWakeOps { get; set; } = new List<PendingWakeOp>();
    }

    public sealed class WakeSourceItem
    {
        public string Kind { get; set; } = ""; // "device" or "task"
        public string Id { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public bool Ignored { get; set; }
    }

    public sealed class WakeEventRecord
    {
        public DateTime Timestamp { get; set; }
        public string Kind { get; set; } = ""; // "timer" or "device"
        public string Source { get; set; } = "";
    }

    public sealed class SleepTelemetry
    {
        public bool Available { get; set; }
        public DateTime? HibernateAt { get; set; }
        public DateTime? ResumedAt { get; set; }
        public double? StartCharge, EndCharge;
        public int? HibernateReason { get; set; }
        public DateTime Timestamp { get; set; }
        public bool WakeHistoryReadable { get; set; } = true;
        public DateTime? StartedAt { get; set; }
        public int SessionCount { get; set; }
        public double UninterruptedSec => StartedAt is DateTime start
            ? Math.Max(SleepSec, (Timestamp.ToUniversalTime() - start.ToUniversalTime()).TotalSeconds)
            : SleepSec;
        public double SleepSec { get; set; }
        public double HwDripsSec { get; set; }
        public double ActiveSec { get; set; }
        public double FirstDripsSec { get; set; }
        public int DripsTransitions { get; set; }
        public bool Disconnected { get; set; }
        public List<WakeEventRecord> UnwantedWakes24h { get; set; } = new List<WakeEventRecord>();
    }

    public sealed class SystemSnapshot
    {
        public bool Ok { get; set; }
        public string? Error { get; set; }
        public bool IsAcOnline { get; set; }
        public bool SupportsHybridSleep { get; set; }
        public bool SupportsStandbyNetwork { get; set; }
        public int? AcConnectivityPolicy { get; set; }
        public int? DcConnectivityPolicy { get; set; }
        public int BatteryPercent { get; set; }
        public SleepSettings Live { get; set; } = new SleepSettings();
        public SleepProfile DetectedProfile { get; set; } = SleepProfile.Custom;
        public List<WakeSourceItem> WakeSources { get; set; } = new List<WakeSourceItem>();
        public SleepTelemetry LastSleep { get; set; } = new SleepTelemetry();
    }

    static class SleepEngine
    {
        const string BudgetGuid = "9fe527be-1b70-48da-930d-7bcf17b44990";
        const string IntervalGuid = "61f45dfe-1919-4180-bb46-8cc70e0b38f1";
        static string AdaptiveBackup => Path.Combine(HubSettings.Dir, "adaptive-hibernate-backup.json");
        internal record AdaptiveValues(string Scheme, int Percent, int Seconds);

        static Dictionary<string, AdaptiveValues> LoadBackups(bool archiveDamage = false)
        {
            var valid = new Dictionary<string, AdaptiveValues>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(AdaptiveBackup)) return valid;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(AdaptiveBackup));
                if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) throw new System.Text.Json.JsonException();
                bool damaged = false;
                foreach (var entry in doc.RootElement.EnumerateObject())
                {
                    var v = entry.Value;
                    if (Guid.TryParse(entry.Name, out var id) && v.ValueKind == System.Text.Json.JsonValueKind.Object &&
                        v.TryGetProperty("Scheme", out var key) && Guid.TryParse(key.ToString(), out var stored) && stored == id &&
                        v.TryGetProperty("Percent", out var pct) && pct.ValueKind == System.Text.Json.JsonValueKind.Number &&
                        pct.TryGetInt32(out int percent) && percent is >= 0 and <= 100 &&
                        v.TryGetProperty("Seconds", out var sec) && sec.ValueKind == System.Text.Json.JsonValueKind.Number &&
                        sec.TryGetInt32(out int seconds) && seconds >= 0)
                        valid[id.ToString()] = new(id.ToString(), percent, seconds);
                    else damaged = true;
                }
                if (damaged) ArchiveInvalidBackup();
            }
            catch (System.Text.Json.JsonException) { ArchiveInvalidBackup(); }
            return valid;

            void ArchiveInvalidBackup()
            {
                if (!archiveDamage) return;
                string archive = AdaptiveBackup + ".damaged";
                File.Copy(AdaptiveBackup, File.Exists(archive) ? archive + "." + Guid.NewGuid() : archive);
            }
        }

        internal static bool HasAdaptiveBackup(string scheme) => LoadBackups().ContainsKey(scheme);

        static void SaveBackups(Dictionary<string, AdaptiveValues> backups)
        {
            Directory.CreateDirectory(HubSettings.Dir);
            string tmp = AdaptiveBackup + "." + Guid.NewGuid() + ".tmp";
            try
            {
                File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(backups));
                File.Move(tmp, AdaptiveBackup, true);
            }
            finally { File.Delete(tmp); }
        }

        static string ActiveScheme() => Guid.Parse(Regex.Match(RunPowerCfg("/getactivescheme"),
            @"[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}").Value).ToString();

        internal static AdaptiveValues ReadAdaptive()
        {
            string scheme = ActiveScheme();
            return ReadScheme(scheme);
        }

        static AdaptiveValues ReadScheme(string scheme)
        {
            string text = RunPowerCfg($"/qh {scheme} SUB_PRESENCE");
            if (!TryReadAcDc(text, BudgetGuid, out _, out int percent) || !TryReadAcDc(text, IntervalGuid, out _, out int seconds) || seconds < 0 || percent is < 0 or > 100)
                throw new InvalidOperationException("Adaptive hibernate settings unavailable");
            return new AdaptiveValues(scheme, percent, seconds);
        }

        internal static (bool Ok, string? Error) ChangeAdaptive(AdaptiveValues expected, int percent, int hours, bool restore)
        {
            try
            {
                if (!IsHibernateEnabled()) return (false, Lang.S("HibDisabledHint"));
                var current = ReadAdaptive();
                if (current != expected) return (false, Lang.S("AdaptiveChanged"));
                var backups = LoadBackups(archiveDamage: true);
                AdaptiveValues target;
                if (restore)
                {
                    if (!backups.TryGetValue(current.Scheme, out var saved)) return (false, Lang.S("AdaptiveMissing"));
                    target = saved;
                }
                else
                {
                    if (percent is < 1 or > 100 || hours is < 1 or > 24) return (false, Lang.S("AdaptiveRange"));
                    target = new(current.Scheme, percent, hours * 3600);
                }
                if (target == current) return (true, null);
                if (backups.TryAdd(current.Scheme, current)) SaveBackups(backups);

                var undo = new Stack<string>();
                void Set(string key, int value, int original)
                {
                    if (value == original) return;
                    string command = $"/setdcvalueindex {current.Scheme} SUB_PRESENCE {key}";
                    RunPowerCfg($"{command} {value}");
                    undo.Push($"{command} {original}");
                }
                try
                {
                    Set(BudgetGuid, target.Percent, current.Percent);
                    Set(IntervalGuid, target.Seconds, current.Seconds);
                    if (ActiveScheme() != current.Scheme) throw new InvalidOperationException();
                    RunPowerCfg($"/setactive {current.Scheme}");
                    if (ReadAdaptive() != target) throw new InvalidOperationException();
                    return (true, null);
                }
                catch
                {
                    bool ok = true;
                    foreach (string command in undo)
                        try { RunPowerCfg(command); } catch { ok = false; }
                    try
                    {
                        if (ActiveScheme() == current.Scheme) RunPowerCfg($"/setactive {current.Scheme}");
                        ok &= ReadScheme(current.Scheme) == current;
                    }
                    catch { ok = false; }
                    return (false, Lang.S(ok ? "AdaptiveFailed" : "AdaptiveRollback"));
                }
            }
            catch (Exception) { return (false, Lang.S("AdaptiveUnavailable")); }
        }

        private const string HibernateMenuKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\FlyoutMenuSettings";
        private const string ExplorerPolicyKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Explorer";
        private const string StartPolicyKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\PolicyManager\current\device\Start";
        private const string ShowHibernateOption = "ShowHibernateOption";
        const string SubSleep = "238c9fa8-0aad-41ed-83f4-97be242c8f20";
        const string SubVideo = "7516b95f-f776-4464-8c53-06167f40cc99";
        const string SubNone = "fea3413e-7e05-4911-9a71-700331f1c294";
        const string SubButtons = "4f971e89-eebd-4455-a8de-9e59040e7347";

        const string GuidStandbyIdle = "29f6c1db-86da-48c5-9fdb-f2b67b1f44da";
        const string GuidVideoIdle = "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e";
        const string GuidHibernateIdle = "9d7815a6-7ee4-497e-8888-515a05f02364";
        const string GuidRtcWake = "bd3b718a-0680-4d9d-8ab2-e1d2b4ac806d";
        const string GuidHybridSleep = "94ac6d29-73ce-41a6-809f-6363ba21b47e";
        const string GuidConnectivity = "f15576e8-98b7-4186-b944-eafa664402d9";
        const string GuidPowerButton = "7648efa3-dd9c-4e3e-b566-50f929386280";

        static readonly string ConfigDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClawSleep");
        static readonly string ConfigPath = Path.Combine(ConfigDir, "config.json");
        static readonly string LogPath = Path.Combine(ConfigDir, "clawsleep.log");

        [StructLayout(LayoutKind.Sequential)]
        struct SystemPowerStatus
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll")]
        static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

        // Native SYSTEM_POWER_CAPABILITIES on Windows 11, including its trailing wake states.
        [StructLayout(LayoutKind.Explicit, Size = 76)]
        private struct PowerCapabilities
        {
            [FieldOffset(5)] public byte SystemS3;
            [FieldOffset(17)] public byte FastSystemS4;
            [FieldOffset(20)] public byte AoAc;
            [FieldOffset(23)] public byte AoAcConnectivitySupported;
        }

        [DllImport("powrprof.dll")]
        private static extern int CallNtPowerInformation(int level, IntPtr input, uint inputSize,
            out PowerCapabilities output, uint outputSize);

        private static (bool Hybrid, bool Network, int? AcPolicy, int? DcPolicy) QueryPowerSupport()
        {
            const int systemPowerCapabilities = 4;
            bool available = CallNtPowerInformation(systemPowerCapabilities, IntPtr.Zero, 0,
                out var capabilities, (uint)Marshal.SizeOf<PowerCapabilities>()) == 0;
            using var policy = Registry.LocalMachine.OpenSubKey(
                $@"SOFTWARE\Policies\Microsoft\Power\PowerSettings\{GuidConnectivity}");
            return (available && capabilities.SystemS3 != 0 && capabilities.FastSystemS4 != 0,
                available && capabilities.AoAc != 0 && capabilities.AoAcConnectivitySupported != 0, policy?.GetValue("ACSettingIndex") as int?,
                policy?.GetValue("DCSettingIndex") as int?);
        }

        public static SleepSettings Preset(SleepProfile profile) => profile switch
        {
            SleepProfile.Portable => new SleepSettings
            {
                AcSleepSec = 0, DcSleepSec = 600,
                AcHibSec = 0, DcHibSec = 10800,
                ButtonAction = 1, Connectivity = 0, RtcWake = 0, HybridSleep = 0
            },
            SleepProfile.HibernateOnly => new SleepSettings
            {
                AcSleepSec = 0, DcSleepSec = 0,
                AcHibSec = 0, DcHibSec = 600,
                ButtonAction = 2, Connectivity = 0, RtcWake = 0, HybridSleep = 0
            },
            SleepProfile.SleepEverywhere => new SleepSettings
            {
                AcSleepSec = 600, DcSleepSec = 600,
                AcHibSec = 1800, DcHibSec = 1800,
                ButtonAction = 1, Connectivity = 0, RtcWake = 0, HybridSleep = 0
            },
            _ => Preset(SleepProfile.Portable)
        };

        public static SleepProfile DetectProfile(SleepSettings s)
        {
            if (s.Matches(Preset(SleepProfile.Portable))) return SleepProfile.Portable;
            if (s.Matches(Preset(SleepProfile.HibernateOnly))) return SleepProfile.HibernateOnly;
            if (s.Matches(Preset(SleepProfile.SleepEverywhere))) return SleepProfile.SleepEverywhere;
            return SleepProfile.Custom;
        }

        private static readonly object _cfgLock = new();

        public static AppConfig LoadConfig()
        {
            lock (_cfgLock)
            {
                string path = File.Exists(ConfigPath) ? ConfigPath :
                    Path.Combine(HubSettings.Dir, "legacy-backup", "ClawSleep-roaming", "config.json");
                if (!File.Exists(path)) return new AppConfig();
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        var ser = new DataContractJsonSerializer(typeof(AppConfig));
                        var cfg = ser.ReadObject(fs) as AppConfig;
                        if (cfg == null) return new AppConfig();
                        cfg.Language = Lang.Normalize(cfg.Language);
                        cfg.Settings ??= Preset(SleepProfile.Portable);
                        cfg.IgnoredWakeSources ??= new List<string>();
                        cfg.DisabledWakeSources ??= new List<WakeSourceItem>();
                        cfg.PendingWakeOps ??= new List<PendingWakeOp>();
                        ReconcilePendingWakeOps(cfg);
                        return cfg;
                    }
                    catch (IOException) when (attempt < 2)
                    {
                        System.Threading.Thread.Sleep(50);
                    }
                    catch
                    {
                        break;
                    }
                }
                return new AppConfig();
            }
        }

        public static void SaveConfig(AppConfig cfg) => TrySaveConfig(cfg, out _);

        public static bool TrySaveConfig(AppConfig cfg, out string? error)
        {
            error = null;
            lock (_cfgLock)
            {
                try
                {
                    Directory.CreateDirectory(ConfigDir);
                    using var ms = new MemoryStream();
                    var ser = new DataContractJsonSerializer(typeof(AppConfig));
                    ser.WriteObject(ms, cfg);
                    string tmp = $"{ConfigPath}.{Guid.NewGuid():N}.tmp";
                    File.WriteAllBytes(tmp, ms.ToArray());
                    File.Move(tmp, ConfigPath, true);
                    return true;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    return false;
                }
            }
        }

        public static void Log(string msg)
        {
            try
            {
                Directory.CreateDirectory(ConfigDir);
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | {msg}{Environment.NewLine}", Encoding.UTF8);
            }
            catch { }
        }

        public static SystemSnapshot Query(AppConfig? cfg = null)
        {
            cfg ??= LoadConfig();
            var snap = new SystemSnapshot();

            if (GetSystemPowerStatus(out var pwr))
            {
                snap.IsAcOnline = pwr.ACLineStatus == 1;
                snap.BatteryPercent = pwr.BatteryLifePercent <= 100 ? pwr.BatteryLifePercent : -1;
            }

            try
            {
                var sleepText = RunPowerCfg($"/qh SCHEME_CURRENT {SubSleep}");
                var noneText = RunPowerCfg($"/qh SCHEME_CURRENT {SubNone}");
                var btnText = RunPowerCfg($"/qh SCHEME_CURRENT {SubButtons}");

                var live = new SleepSettings();
                (snap.SupportsHybridSleep, snap.SupportsStandbyNetwork,
                    snap.AcConnectivityPolicy, snap.DcConnectivityPolicy) = QueryPowerSupport();
                bool okAll =
                    TryReadAcDc(sleepText, GuidStandbyIdle, out int acS, out int dcS) &
                    TryReadAcDc(sleepText, GuidHibernateIdle, out int acH, out int dcH) &
                    TryReadAcDc(sleepText, GuidRtcWake, out int acR, out int dcR) &
                    TryReadAcDc(btnText, GuidPowerButton, out int acB, out int dcB);
                bool hasHybrid = TryReadAcDc(sleepText, GuidHybridSleep, out int acHyb, out int dcHyb);
                bool hasNetwork = TryReadAcDc(noneText, GuidConnectivity, out int acC, out int dcC);
                snap.SupportsHybridSleep &= hasHybrid;
                snap.SupportsStandbyNetwork &= hasNetwork;

                live.AcSleepSec = acS;
                live.DcSleepSec = dcS;
                live.AcHibSec = acH;
                live.DcHibSec = dcH;
                live.RtcWake = acR;
                live.HybridSleep = acHyb;
                live.Connectivity = acC;
                live.ButtonAction = acB;
                live.BatteryConnectivity = dcC;
                live.BatteryRtcWake = dcR;
                live.BatteryHybridSleep = dcHyb;
                live.BatteryButtonAction = dcB;

                snap.Live = live;
                snap.DetectedProfile = DetectProfile(live);
                snap.Ok = okAll;
                if (!okAll) snap.Error = "Failed to parse one or more power scheme values.";
            }
            catch (Exception ex)
            {
                snap.Ok = false;
                snap.Error = ex.Message;
            }

            snap.WakeSources = QueryWakeSources(cfg);
            snap.LastSleep = QueryLastSleepTelemetry();
            return snap;
        }

        public static bool IsHibernateEnabled()
        {
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
                return key?.GetValue("HibernateEnabled") is 1 && key.GetValue("HiberFileType") is not 1;
            }
            catch
            {
                return false;
            }
        }

        internal static HibernateMenuState GetHibernateMenuState() =>
            ResolveHibernateMenuState(
                Registry.GetValue(HibernateMenuKey, ShowHibernateOption, null) as int?,
                Registry.GetValue(ExplorerPolicyKey, ShowHibernateOption, null) as int?,
                Registry.GetValue(StartPolicyKey, "HideHibernate", null) as int?);

        internal static HibernateMenuState ResolveHibernateMenuState(int? preference, int? policy, int? hide) =>
            policy == 0 || hide == 1 ? HibernateMenuState.Blocked :
            policy == 1 || preference == 1 ? HibernateMenuState.Shown : HibernateMenuState.Hidden;

        internal static (bool Ok, string? Error) SetUpHibernateElevated(bool menuOnly)
        {
            try
            {
                if (menuOnly)
                {
                    if (!IsHibernateEnabled()) return (false, Lang.S("HibDisabledHint"));
                    var menu = GetHibernateMenuState();
                    if (menu == HibernateMenuState.Blocked) return (false, Lang.S("HibernateMenuBlocked"));
                    if (menu == HibernateMenuState.Shown) return (true, null);
                }
                else if (IsHibernateEnabled())
                    return (true, null);

                if (string.IsNullOrEmpty(Environment.ProcessPath)) return (false, Lang.S("UacFail"));
                var psi = new ProcessStartInfo(Environment.ProcessPath,
                    menuOnly ? "--show-hibernate-menu" : "--enable-hibernate")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using var p = Process.Start(psi);
                if (p == null) return (false, Lang.S("UacFail"));
                if (!p.WaitForExit(30000)) return (false, Lang.S("TimeoutErr"));
                if (p.ExitCode == 2) return (false, Lang.S("HibernateMenuBlocked"));
                if (p.ExitCode == 3) return (false, Lang.S("HibDisabledHint"));
                if (p.ExitCode != 0 || !IsHibernateEnabled() ||
                    (menuOnly && GetHibernateMenuState() != HibernateMenuState.Shown))
                    return (false, Lang.S(menuOnly ? "HibernateMenuFailed" : "HibernateSetupFailed"));
                return (true, null);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return (false, Lang.S("UacFail")); }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        internal static int RunHibernateSetup(bool menuOnly)
        {
            try
            {
                if (menuOnly)
                {
                    if (!IsHibernateEnabled()) return 3;
                    var menu = GetHibernateMenuState();
                    if (menu == HibernateMenuState.Blocked) return 2;
                    if (menu == HibernateMenuState.Hidden)
                        Registry.SetValue(HibernateMenuKey, ShowHibernateOption, 1, RegistryValueKind.DWord);
                    return GetHibernateMenuState() == HibernateMenuState.Shown ? 0 : 1;
                }

                if (IsHibernateEnabled()) return 0;
                string powercfg = Path.Combine(Environment.SystemDirectory, "powercfg.exe");
                if (RunExe(powercfg, "/hibernate on").ExitCode != 0) return 1;
                if (!IsHibernateEnabled() && RunExe(powercfg, "/hibernate /type full").ExitCode != 0) return 1;
                return IsHibernateEnabled() ? 0 : 1;
            }
            catch { return 1; }
        }

        public static (bool Ok, string? Error) Apply(SleepSettings s)
        {
            try
            {
                string sleepText = RunPowerCfg($"/qh SCHEME_CURRENT {SubSleep}");
                string videoText = RunPowerCfg($"/qh SCHEME_CURRENT {SubVideo}");
                string noneText = RunPowerCfg($"/qh SCHEME_CURRENT {SubNone}");
                string btnText = RunPowerCfg($"/qh SCHEME_CURRENT {SubButtons}");

                if (!TryReadAcDc(sleepText, GuidStandbyIdle, out int prevAcSleep, out int prevDcSleep) ||
                    !TryReadAcDc(videoText, GuidVideoIdle, out int prevAcVideo, out int prevDcVideo) ||
                    !TryReadAcDc(sleepText, GuidHibernateIdle, out int prevAcHib, out int prevDcHib) ||
                    !TryReadAcDc(btnText, GuidPowerButton, out int prevAcBtn, out int prevDcBtn) ||
                    !TryReadAcDc(sleepText, GuidRtcWake, out int prevAcRtc, out int prevDcRtc))
                {
                    return (false, "Failed to read current power scheme values before applying changes.");
                }

                bool hibernateEnabled = IsHibernateEnabled();
                var support = QueryPowerSupport();
                bool hasHybrid = TryReadAcDc(sleepText, GuidHybridSleep, out int prevAcHyb, out int prevDcHyb);
                bool hasNetwork = TryReadAcDc(noneText, GuidConnectivity, out int prevAcConn, out int prevDcConn);
                var steps = new List<(string ApplyArgs, string RollbackArgs)>();
                void AddStep(bool battery, string subgroup, string setting, int requested, int previous)
                {
                    if (requested == previous) return;
                    string source = battery ? "/setdcvalueindex" : "/setacvalueindex";
                    string command = $"{source} SCHEME_CURRENT {subgroup} {setting}";
                    steps.Add(($"{command} {requested}", $"{command} {previous}"));
                }

                AddStep(false, SubSleep, GuidStandbyIdle, s.AcSleepSec, prevAcSleep);
                AddStep(true, SubSleep, GuidStandbyIdle, s.DcSleepSec, prevDcSleep);
                if (s.AcSleepSec != prevAcSleep) AddStep(false, SubVideo, GuidVideoIdle, s.AcSleepSec, prevAcVideo);
                if (s.DcSleepSec != prevDcSleep) AddStep(true, SubVideo, GuidVideoIdle, s.DcSleepSec, prevDcVideo);
                if (hibernateEnabled)
                {
                    AddStep(false, SubSleep, GuidHibernateIdle, s.AcHibSec, prevAcHib);
                    AddStep(true, SubSleep, GuidHibernateIdle, s.DcHibSec, prevDcHib);
                }
                int batteryButtonAction = s.BatteryButtonAction ?? s.ButtonAction;
                if (hibernateEnabled || s.ButtonAction != 2)
                    AddStep(false, SubButtons, GuidPowerButton, s.ButtonAction, prevAcBtn);
                if (hibernateEnabled || batteryButtonAction != 2)
                    AddStep(true, SubButtons, GuidPowerButton, batteryButtonAction, prevDcBtn);
                if (support.Network && hasNetwork && support.AcPolicy == null)
                    AddStep(false, SubNone, GuidConnectivity, s.Connectivity, prevAcConn);
                if (support.Network && hasNetwork && support.DcPolicy == null)
                    AddStep(true, SubNone, GuidConnectivity, s.BatteryConnectivity ?? s.Connectivity, prevDcConn);
                AddStep(false, SubSleep, GuidRtcWake, s.RtcWake, prevAcRtc);
                AddStep(true, SubSleep, GuidRtcWake, s.BatteryRtcWake ?? s.RtcWake, prevDcRtc);
                if (hibernateEnabled && support.Hybrid && hasHybrid)
                {
                    AddStep(false, SubSleep, GuidHybridSleep, s.HybridSleep, prevAcHyb);
                    AddStep(true, SubSleep, GuidHybridSleep, s.BatteryHybridSleep ?? s.HybridSleep, prevDcHyb);
                }
                if (steps.Count == 0) return (true, null);
                steps.Add(("/setactive SCHEME_CURRENT", "/setactive SCHEME_CURRENT"));

                var applied = new List<string>();
                string RollbackApplied()
                {
                    var rbErrors = new List<string>();
                    for (int i = applied.Count - 1; i >= 0; i--)
                    {
                        try
                        {
                            var (rbCode, rbOut) = RunExe("powercfg.exe", applied[i]);
                            if (rbCode != 0) rbErrors.Add($"{applied[i]} -> {rbCode} {rbOut.Trim()}");
                        }
                        catch (Exception rbEx) { rbErrors.Add($"{applied[i]} -> {rbEx.Message}"); }
                    }
                    try
                    {
                        var (actCode, actOut) = RunExe("powercfg.exe", "/setactive SCHEME_CURRENT");
                        if (actCode != 0) rbErrors.Add($"/setactive -> {actCode} {actOut.Trim()}");
                    }
                    catch (Exception actEx) { rbErrors.Add($"/setactive -> {actEx.Message}"); }
                    return rbErrors.Count == 0 ? "" : " | rollback errors: " + string.Join("; ", rbErrors);
                }

                foreach (var (applyArgs, rollbackArgs) in steps)
                {
                    try
                    {
                        var (code, output) = RunExe("powercfg.exe", applyArgs);
                        if (code != 0)
                            return (false, $"powercfg {applyArgs} exited {code}: {output.Trim()}" + RollbackApplied());
                    }
                    catch (Exception ex)
                    {
                        return (false, $"powercfg {applyArgs} failed: {ex.Message}" + RollbackApplied());
                    }
                    applied.Add(rollbackArgs);
                }
                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        public static List<WakeSourceItem> QueryWakeSources(AppConfig cfg)
        {
            ReconcilePendingWakeOps(cfg);
            var list = new List<WakeSourceItem>();
            var ignored = new HashSet<string>(cfg.IgnoredWakeSources, StringComparer.OrdinalIgnoreCase);

            try
            {
                var armed = RunPowerCfg("/devicequery wake_armed");
                var programmable = new HashSet<string>(
                    SplitLines(RunPowerCfg("/devicequery wake_programmable")),
                    StringComparer.OrdinalIgnoreCase);

                foreach (var dev in SplitLines(armed))
                {
                    if (programmable.Count > 0 && !programmable.Contains(dev)) continue;
                    if (dev.Equals("NONE", StringComparison.OrdinalIgnoreCase) ||
                        dev.Equals("НЕТ", StringComparison.OrdinalIgnoreCase)) continue;
                    string id = "device:" + dev;
                    list.Add(new WakeSourceItem
                    {
                        Kind = "device",
                        Id = id,
                        DisplayName = dev,
                        Ignored = ignored.Contains(id)
                    });
                }
            }
            catch { }

            try
            {
                var t = Type.GetTypeFromProgID("Schedule.Service");
                if (t != null)
                {
                    dynamic? svc = Activator.CreateInstance(t);
                    if (svc != null)
                    {
                        svc.Connect();
                        var root = svc.GetFolder("\\");
                        ScanTaskFolder(root, list, ignored);
                    }
                }
            }
            catch { }

            return list;
        }

        static void ScanTaskFolder(dynamic folder, List<WakeSourceItem> list, HashSet<string> ignored)
        {
            try
            {
                dynamic tasks = folder.GetTasks(0);
                foreach (dynamic task in tasks)
                {
                    try
                    {
                        if (!task.Enabled) continue;
                        if (task.Definition?.Settings?.WakeToRun == true)
                        {
                            string path = (string)task.Path;
                            string id = "task:" + path;
                            list.Add(new WakeSourceItem
                            {
                                Kind = "task",
                                Id = id,
                                DisplayName = path,
                                Ignored = ignored.Contains(id)
                            });
                        }
                    }
                    catch { }
                }

                dynamic subs = folder.GetFolders(0);
                foreach (dynamic sub in subs)
                    ScanTaskFolder(sub, list, ignored);
            }
            catch { }
        }

        public static (bool Ok, string? Error, HashSet<string> SucceededIds) DisableWakeSourcesElevated(IEnumerable<WakeSourceItem> items, AppConfig? cfg = null) =>
            SetWakeSourcesElevated(items, false, cfg);

        public static (bool Ok, string? Error, HashSet<string> SucceededIds) RestoreWakeSourcesElevated(IEnumerable<WakeSourceItem> items, AppConfig? cfg = null) =>
            SetWakeSourcesElevated(items, true, cfg);

        private static (HashSet<string> Succeeded, bool Done) ReadWakeResultFile(string resFile)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool done = false;
            try
            {
                if (!File.Exists(resFile)) return (ids, false);
                using var fs = new FileStream(resFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                string? line;
                while ((line = sr.ReadLine()) != null)
                {
                    string t = line.Trim();
                    if (t == "DONE") done = true;
                    else if (t.StartsWith("OK:", StringComparison.Ordinal))
                    {
                        string id = t.Substring(3);
                        if (!string.IsNullOrEmpty(id)) ids.Add(id);
                    }
                }
            }
            catch { }
            return (ids, done);
        }

        public static void ReconcilePendingWakeOps(AppConfig cfg)
        {
            cfg.PendingWakeOps ??= new List<PendingWakeOp>();
            if (cfg.PendingWakeOps.Count == 0) return;

            bool changed = false;
            var toRemove = new List<PendingWakeOp>();
            var filesToDelete = new List<string>();

            // Process strictly oldest -> newest so later enable/disable wins over earlier ones
            foreach (var op in cfg.PendingWakeOps.OrderBy(o => o.CreatedUtc).ToList())
            {
                var (ids, done) = ReadWakeResultFile(op.ResultPath);
                if (ids.Count > 0)
                {
                    if (!op.Enable)
                    {
                        foreach (var w in op.Items)
                        {
                            if (ids.Contains(w.Id) && !cfg.DisabledWakeSources.Any(d => d.Id == w.Id))
                            {
                                cfg.DisabledWakeSources.Add(new WakeSourceItem { Kind = w.Kind, Id = w.Id, DisplayName = w.DisplayName });
                                changed = true;
                            }
                        }
                    }
                    else
                    {
                        int removed = cfg.DisabledWakeSources.RemoveAll(d => ids.Contains(d.Id));
                        if (removed > 0) changed = true;
                    }
                }

                bool expired = (DateTime.UtcNow - op.CreatedUtc).TotalMinutes > 10;
                if (done || expired)
                {
                    toRemove.Add(op);
                    if (!string.IsNullOrEmpty(op.ResultPath)) filesToDelete.Add(op.ResultPath);
                    if (!string.IsNullOrEmpty(op.ScriptPath)) filesToDelete.Add(op.ScriptPath);
                    changed = true;
                }
            }

            if (toRemove.Count > 0)
            {
                foreach (var op in toRemove) cfg.PendingWakeOps.Remove(op);
            }

            if (changed)
            {
                if (!TrySaveConfig(cfg, out _)) return;
            }

            foreach (var f in filesToDelete)
            {
                try { File.Delete(f); } catch { }
            }
        }

        private static (bool Ok, string? Error, HashSet<string> SucceededIds) SetWakeSourcesElevated(IEnumerable<WakeSourceItem> items, bool enable, AppConfig? cfg)
        {
            var targets = items.ToList();
            var succeeded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (targets.Count == 0) return (true, null, succeeded);

            if (cfg != null)
            {
                ReconcilePendingWakeOps(cfg);
                if (cfg.PendingWakeOps != null && cfg.PendingWakeOps.Count > 0)
                    return (false, "Previous wake-source operation is still running; wait for it to finish.", succeeded);
            }

            string verb = enable ? "/deviceenablewake" : "/devicedisablewake";
            string wakeVal = enable ? "$true" : "$false";
            string resFile = Path.Combine(Path.GetTempPath(), $"ClawSleep-WakeRes-{Guid.NewGuid():N}.txt");
            var sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference = 'Stop'");
            sb.AppendLine($"$resFile = '{resFile.Replace("'", "''")}'");
            sb.AppendLine("$failed = $false");
            foreach (var item in targets)
            {
                string esc = item.DisplayName.Replace("'", "''");
                string escId = item.Id.Replace("'", "''");
                sb.AppendLine("try {");
                if (item.Kind == "device")
                {
                    sb.AppendLine($"    & powercfg.exe {verb} '{esc}'");
                    sb.AppendLine($"    if ($LASTEXITCODE -ne 0) {{ throw \"powercfg {verb} failed for '{esc}' ($LASTEXITCODE)\" }}");
                    sb.AppendLine($"    Add-Content -LiteralPath $resFile -Value 'OK:{escId}' -Encoding UTF8");
                }
                else if (item.Kind == "task")
                {
                    int idx = item.DisplayName.LastIndexOf('\\');
                    string taskPath = idx >= 0 ? item.DisplayName.Substring(0, idx + 1) : "\\";
                    string taskName = idx >= 0 ? item.DisplayName.Substring(idx + 1) : item.DisplayName;
                    string ep = taskPath.Replace("'", "''");
                    string en = taskName.Replace("'", "''");
                    sb.AppendLine($"    $t = Get-ScheduledTask -TaskPath '{ep}' -TaskName '{en}' -ErrorAction Stop");
                    sb.AppendLine($"    $t.Settings.WakeToRun = {wakeVal}");
                    sb.AppendLine("    Set-ScheduledTask -InputObject $t -ErrorAction Stop | Out-Null");
                    sb.AppendLine($"    Add-Content -LiteralPath $resFile -Value 'OK:{escId}' -Encoding UTF8");
                }
                sb.AppendLine("} catch { $failed = $true }");
            }
            sb.AppendLine("Add-Content -LiteralPath $resFile -Value 'DONE' -Encoding UTF8");
            sb.AppendLine("if ($failed) { exit 1 }");

            string tempPs1 = Path.Combine(Path.GetTempPath(), $"ClawSleep-Wake-{Guid.NewGuid():N}.ps1");
            bool started = false;
            bool exited = false;
            bool done = false;
            try
            {
                File.WriteAllText(tempPs1, sb.ToString(), new UTF8Encoding(true));
                var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{tempPs1}\"")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using var p = Process.Start(psi);
                if (p == null) return (false, "Failed to start elevated PowerShell", succeeded);
                started = true;
                exited = p.WaitForExit(30000);

                var res = ReadWakeResultFile(resFile);
                done = res.Done;
                foreach (var id in res.Succeeded) succeeded.Add(id);

                if (!exited && !done)
                {
                    if (cfg != null)
                    {
                        cfg.PendingWakeOps ??= new List<PendingWakeOp>();
                        cfg.PendingWakeOps.Add(new PendingWakeOp
                        {
                            Enable = enable,
                            ResultPath = resFile,
                            ScriptPath = tempPs1,
                            CreatedUtc = DateTime.UtcNow,
                            Items = targets.Select(t => new WakeSourceItem { Kind = t.Kind, Id = t.Id, DisplayName = t.DisplayName }).ToList()
                        });
                        SaveConfig(cfg);
                    }
                    return (false, "Elevated wake-source operation timed out (still running).", succeeded);
                }

                if (!p.HasExited) p.WaitForExit(2000);
                if (p.HasExited)
                {
                    return p.ExitCode == 0
                        ? (true, null, succeeded)
                        : (false, $"Elevated script exited {p.ExitCode}", succeeded);
                }
                return succeeded.Count == targets.Count
                    ? (true, null, succeeded)
                    : (false, "Elevated wake-source script finished items, process still exiting.", succeeded);
            }
            catch (Exception ex)
            {
                return (false, ex.Message, succeeded);
            }
            finally
            {
                if (!started || exited || done)
                {
                    try { File.Delete(tempPs1); } catch { }
                    try { File.Delete(resFile); } catch { }
                }
            }
        }

        public static SleepTelemetry QueryLastSleepTelemetry()
        {
            var res = new SleepTelemetry();

            try
            {
                var wakeQuery = new EventLogQuery(
                    "System",
                    PathType.LogName,
                    "*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1]]")
                {
                    ReverseDirection = true
                };

                DateTime cutoff = DateTime.Now.AddHours(-24);
                using var wakeReader = new EventLogReader(wakeQuery);
                while (true)
                {
                    using var ev = wakeReader.ReadEvent();
                    if (ev == null) break;
                    if (ev.TimeCreated.HasValue && ev.TimeCreated.Value < cutoff) break;
                    var map = ParseEventData(ev.ToXml());
                    int.TryParse(map.TryGetValue("WakeSourceType", out var wst) ? wst : "0", out int wakeType);
                    map.TryGetValue("WakeTimerOwner", out var timerOwner);
                    map.TryGetValue("WakeTimerContext", out var timerContext);
                    map.TryGetValue("WakeSourceText", out var sourceText);

                    if (wakeType == 2 || !string.IsNullOrWhiteSpace(timerOwner) || !string.IsNullOrWhiteSpace(timerContext))
                    {
                        string owner = !string.IsNullOrWhiteSpace(timerOwner) ? Path.GetFileName(timerOwner.Trim()) : "";
                        string ctx = !string.IsNullOrWhiteSpace(timerContext) ? timerContext.Trim() : "";
                        string src = string.IsNullOrEmpty(owner) ? ctx : (string.IsNullOrEmpty(ctx) ? owner : $"{owner} ({ctx})");
                        if (string.IsNullOrEmpty(src)) src = "Wake Timer";
                        res.UnwantedWakes24h.Add(new WakeEventRecord
                        {
                            Timestamp = ev.TimeCreated ?? DateTime.Now,
                            Kind = "timer",
                            Source = src
                        });
                    }
                    else if (wakeType == 1 || !string.IsNullOrWhiteSpace(sourceText))
                    {
                        string src = !string.IsNullOrWhiteSpace(sourceText) ? sourceText.Trim() : "Device";
                        res.UnwantedWakes24h.Add(new WakeEventRecord
                        {
                            Timestamp = ev.TimeCreated ?? DateTime.Now,
                            Kind = "device",
                            Source = src
                        });
                    }
                }
            }
            catch { res.WakeHistoryReadable = false; }

            try
            {
                var query = new EventLogQuery(
                    "System",
                    PathType.LogName,
                    "*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=506 or EventID=507 or EventID=42)]]")
                {
                    ReverseDirection = true
                };

                DateTime cutoff = DateTime.Now.AddHours(-24);
                using var reader = new EventLogReader(query);
                var episode = new StandbyEpisode(res);
                DateTime? resume = null, hibernate = null;
                string? resumeBoot = null;
                int? cause = null;
                while (true)
                {
                    using var ev = reader.ReadEvent();
                    if (ev == null) break;
                    DateTime ts = ev.TimeCreated ?? DateTime.Now;
                    if (res.Available && !episode.CanExtend && ts < cutoff) break;

                    var map = ParseEventData(ev.ToXml());
                    if (ev.Id == 42)
                    {
                        if (!res.Available)
                        {
                            hibernate = map.GetValueOrDefault("TargetState") == "5" &&
                                map.GetValueOrDefault("EffectiveState", "5") == "5" ? ts : null;
                            cause = int.TryParse(map.GetValueOrDefault("Reason"), out int code) ? code : null;
                        }
                        continue;
                    }
                    var transition = StandbyTransition.FromEvent(ts, map);
                    if (!res.Available && ev.Id == 507)
                    {
                        if (transition.Reason == 25)
                        {
                            resume = ts;
                            resumeBoot = transition.BootId;
                        }
                        else if (transition.Reason == 20 && hibernate >= ts && resume > hibernate &&
                            resumeBoot != null && resumeBoot == transition.BootId && TryGetSleepDuration(map, out _))
                        {
                            res.HibernateAt = hibernate;
                            res.ResumedAt = resume;
                            res.HibernateReason = cause;
                        }
                        else { resume = hibernate = null; }
                    }
                    if (ev.Id == 506)
                    {
                        if (!res.Available && transition.Reason != 20) resume = hibernate = null;
                        episode.TrackEntry(transition);
                        continue;
                    }

                    bool hasSleep = TryGetSleepDuration(map, out double sleepUs);
                    episode.TrackExit(transition, map, hasSleep, sleepUs);
                    if (!hasSleep) continue;
                    int reason = transition.Reason;
                    // Kernel-Power 507 Reason 14 or 32 indicates a Modern Standby timer/maintenance wake
                    if (ts >= cutoff && (reason == 14 || reason == 32))
                    {
                        res.UnwantedWakes24h.Add(new WakeEventRecord
                        {
                            Timestamp = ts,
                            Kind = "timer",
                            Source = $"Modern Standby Timer (Reason {reason})"
                        });
                    }
                }
            }
            catch { res.WakeHistoryReadable = false; }

            res.UnwantedWakes24h.Sort((a, b) => b.Timestamp.CompareTo(a.Timestamp));
            return res;
        }

        private readonly record struct StandbyTransition(DateTime Timestamp, int Reason, string? BootId,
            string? ScenarioId, bool StandbyContinues)
        {
            public static StandbyTransition FromEvent(DateTime timestamp, Dictionary<string, string> data)
            {
                int.TryParse(data.GetValueOrDefault("Reason"), out int reason);
                return new StandbyTransition(timestamp, reason, data.GetValueOrDefault("BootId"),
                    data.GetValueOrDefault("ScenarioInstanceIdV2"),
                    bool.TryParse(data.GetValueOrDefault("IsCsSessionInProgressOnExit"), out bool continues) && continues);
            }
        }

        // EventLogReader returns newest first: a 507 exit, its matching 506 entry, then the previous 507.
        private sealed class StandbyEpisode(SleepTelemetry result)
        {
            private StandbyTransition? _oldestExit;
            private StandbyTransition? _matchingEntry;
            public bool CanExtend { get; private set; } = true;

            public void TrackEntry(StandbyTransition entry)
            {
                if (!CanExtend || _oldestExit is not StandbyTransition exit) return;
                if (_matchingEntry != null || string.IsNullOrEmpty(exit.BootId) ||
                    string.IsNullOrEmpty(exit.ScenarioId) || entry.BootId != exit.BootId ||
                    entry.ScenarioId != exit.ScenarioId || entry.Timestamp > exit.Timestamp)
                {
                    CanExtend = false;
                    return;
                }

                _matchingEntry = entry;
                result.StartedAt = entry.Timestamp;
            }

            public void TrackExit(StandbyTransition exit, Dictionary<string, string> data, bool hasSleep, double sleepUs)
            {
                if (!CanExtend) return;
                if (_oldestExit != null && (!hasSleep || _matchingEntry is not StandbyTransition entry ||
                    !IsContinuousTransition(exit, entry)))
                {
                    CanExtend = false;
                    return;
                }
                if (!hasSleep) return;

                double? Charge(string point) =>
                    double.TryParse(data.GetValueOrDefault("SleepEnergyCapacityAt" + point), out double capacity) &&
                    double.TryParse(data.GetValueOrDefault("SleepFullEnergyCapacityAt" + point), out double full) &&
                    full > 0 && capacity >= 0 && capacity <= full ? 100 * capacity / full : null;
                result.StartCharge = Charge("Start");
                if (_oldestExit == null)
                {
                    result.Timestamp = exit.Timestamp;
                    result.EndCharge = Charge("End");
                }
                _oldestExit = exit;
                _matchingEntry = null;
                result.StartedAt = null; // Next 506, if present, supplies this segment's start.

                string? hardware = data.GetValueOrDefault("SleepHwDripsResidencyInUs") ??
                    data.GetValueOrDefault("HwDripsResidencyInUs");
                result.HwDripsSec += double.TryParse(hardware, NumberStyles.None, CultureInfo.InvariantCulture, out double hwUs)
                    ? hwUs / 1_000_000.0 : double.NaN;
                result.SleepSec += sleepUs / 1_000_000.0;
                if (double.TryParse(data.GetValueOrDefault("ActiveResidencyInUs"), NumberStyles.None, CultureInfo.InvariantCulture, out double activeUs))
                    result.ActiveSec += activeUs / 1_000_000.0;
                if (double.TryParse(data.GetValueOrDefault("FirstDripsEntryInUs"), NumberStyles.None, CultureInfo.InvariantCulture, out double firstUs))
                    result.FirstDripsSec = firstUs / 1_000_000.0;
                if (int.TryParse(data.GetValueOrDefault("DripsTransitions"), out int transitions))
                    result.DripsTransitions += transitions;
                bool disconnected = bool.TryParse(data.GetValueOrDefault("DisconnectedStandby"), out bool disc) && disc;
                result.Disconnected = result.SessionCount == 0 ? disconnected : result.Disconnected && disconnected;
                result.SessionCount++;
                result.Available = true;
            }

            private static bool IsContinuousTransition(StandbyTransition exit, StandbyTransition nextEntry)
            {
                var gap = nextEntry.Timestamp.ToUniversalTime() - exit.Timestamp.ToUniversalTime();
                return exit.StandbyContinues && exit.Reason is 55 or 56 or 57 && exit.Reason == nextEntry.Reason &&
                    exit.BootId == nextEntry.BootId && gap >= TimeSpan.Zero && gap <= TimeSpan.FromSeconds(2);
            }
        }

        private static bool TryGetSleepDuration(Dictionary<string, string> data, out double durationUs)
        {
            durationUs = 0;
            if (data.TryGetValue("SleepEntered", out string? entered) &&
                !string.Equals(entered, "true", StringComparison.OrdinalIgnoreCase)) return false;
            if (!data.TryGetValue("SleepDurationInUs", out string? duration))
                data.TryGetValue("DurationInUs", out duration);
            return double.TryParse(duration, NumberStyles.None, CultureInfo.InvariantCulture, out durationUs) &&
                double.IsFinite(durationUs) && durationUs > 0;
        }

        static Dictionary<string, string> ParseEventData(string xml)
        {
            var doc = XDocument.Parse(xml);
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in doc.Descendants().Where(x => x.Name.LocalName == "Data"))
            {
                var name = d.Attribute("Name")?.Value;
                if (!string.IsNullOrEmpty(name)) map[name!] = d.Value;
            }
            return map;
        }

        public static string GenerateScript(SleepSettings s, IEnumerable<WakeSourceItem>? wakeItems = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# ClawSleep exported power configuration script");
            sb.AppendLine("# Run as Administrator if disabling wake-armed devices or scheduled tasks.");
            sb.AppendLine();
            sb.AppendLine($"$subSleep = '{SubSleep}'");
            sb.AppendLine($"$subVideo = '{SubVideo}'");
            sb.AppendLine($"$subNone = '{SubNone}'");
            sb.AppendLine($"$subButtons = '{SubButtons}'");
            sb.AppendLine();
            sb.AppendLine($"powercfg /setacvalueindex SCHEME_CURRENT $subSleep {GuidStandbyIdle} {s.AcSleepSec}");
            sb.AppendLine($"powercfg /setdcvalueindex SCHEME_CURRENT $subSleep {GuidStandbyIdle} {s.DcSleepSec}");
            sb.AppendLine($"powercfg /setacvalueindex SCHEME_CURRENT $subVideo {GuidVideoIdle} {s.AcSleepSec}");
            sb.AppendLine($"powercfg /setdcvalueindex SCHEME_CURRENT $subVideo {GuidVideoIdle} {s.DcSleepSec}");
            sb.AppendLine($"powercfg /setacvalueindex SCHEME_CURRENT $subSleep {GuidHibernateIdle} {s.AcHibSec}");
            sb.AppendLine($"powercfg /setdcvalueindex SCHEME_CURRENT $subSleep {GuidHibernateIdle} {s.DcHibSec}");
            sb.AppendLine($"powercfg /setacvalueindex SCHEME_CURRENT $subButtons {GuidPowerButton} {s.ButtonAction}");
            sb.AppendLine($"powercfg /setdcvalueindex SCHEME_CURRENT $subButtons {GuidPowerButton} {s.BatteryButtonAction ?? s.ButtonAction}");
            sb.AppendLine($"powercfg /setacvalueindex SCHEME_CURRENT $subNone {GuidConnectivity} {s.Connectivity}");
            sb.AppendLine($"powercfg /setdcvalueindex SCHEME_CURRENT $subNone {GuidConnectivity} {s.BatteryConnectivity ?? s.Connectivity}");
            sb.AppendLine($"powercfg /setacvalueindex SCHEME_CURRENT $subSleep {GuidRtcWake} {s.RtcWake}");
            sb.AppendLine($"powercfg /setdcvalueindex SCHEME_CURRENT $subSleep {GuidRtcWake} {s.BatteryRtcWake ?? s.RtcWake}");
            sb.AppendLine($"powercfg /setacvalueindex SCHEME_CURRENT $subSleep {GuidHybridSleep} {s.HybridSleep}");
            sb.AppendLine($"powercfg /setdcvalueindex SCHEME_CURRENT $subSleep {GuidHybridSleep} {s.BatteryHybridSleep ?? s.HybridSleep}");
            sb.AppendLine("powercfg /setactive SCHEME_CURRENT");

            if (wakeItems != null)
            {
                var devices = wakeItems.Where(w => w.Kind == "device" && !w.Ignored).ToList();
                if (devices.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("# Optional (requires Administrator): disable wake-armed devices");
                    foreach (var d in devices)
                        sb.AppendLine($"# powercfg /devicedisablewake \"{d.DisplayName}\"");
                }
            }

            sb.AppendLine();
            sb.AppendLine("Write-Output 'ClawSleep settings applied.'");
            return sb.ToString();
        }

        static void ReadAcDc(string text, string settingGuid, out int ac, out int dc) =>
            TryReadAcDc(text, settingGuid, out ac, out dc);

        static bool TryReadAcDc(string text, string settingGuid, out int ac, out int dc)
        {
            ac = 0;
            dc = 0;
            int idx = text.IndexOf(settingGuid, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return false;

            int afterGuid = idx + settingGuid.Length;
            var nextGuid = Regex.Match(
                text.Substring(afterGuid),
                @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
            string slice = nextGuid.Success
                ? text.Substring(idx, settingGuid.Length + nextGuid.Index)
                : text.Substring(idx);
            var matches = Regex.Matches(slice, @"0x([0-9a-fA-F]{8})");
            if (matches.Count < 2) return false;

            ac = Convert.ToInt32(matches[matches.Count - 2].Groups[1].Value, 16);
            dc = Convert.ToInt32(matches[matches.Count - 1].Groups[1].Value, 16);
            return true;
        }

        static IEnumerable<string> SplitLines(string text) =>
            text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0);

        static string RunPowerCfg(string args)
        {
            var (code, output) = RunExe("powercfg.exe", args);
            if (code != 0) throw new InvalidOperationException($"powercfg {args} exited {code}: {output.Trim()}");
            return output;
        }

        static (int ExitCode, string Output) RunExe(string exe, string args)
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            })!;
            using var outMs = new MemoryStream();
            using var errMs = new MemoryStream();
            var tOut = p.StandardOutput.BaseStream.CopyToAsync(outMs);
            var tErr = p.StandardError.BaseStream.CopyToAsync(errMs);
            System.Threading.Tasks.Task.WaitAll(new[] { tOut, tErr }, 10000);
            p.WaitForExit(10000);
            string stdout = DecodeConsoleBytes(outMs.ToArray());
            string stderr = DecodeConsoleBytes(errMs.ToArray());
            return (p.ExitCode, string.IsNullOrWhiteSpace(stdout) ? stderr : stdout);
        }

        static readonly bool _codePagesRegistered = RegisterCodePages();
        static bool RegisterCodePages()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return true;
        }

        static string DecodeConsoleBytes(byte[] bytes)
        {
            _ = _codePagesRegistered;
            if (bytes.Length == 0) return "";
            try
            {
                return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
            }
            catch
            {
                try
                {
                    return Encoding.GetEncoding(CultureInfo.InstalledUICulture.TextInfo.OEMCodePage).GetString(bytes);
                }
                catch
                {
                    return Encoding.Default.GetString(bytes);
                }
            }
        }
    }
}

