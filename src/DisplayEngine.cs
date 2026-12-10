using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ClawHub
{
    public static class DisplayEngine
    {
        [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern bool InstallColorProfileW(string? pMachineName, string pProfileName);

        [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern bool UninstallColorProfileW(string? pMachineName, string pProfileName, bool bDeleteFile);

        [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern bool WcsAssociateColorProfileWithDevice(uint scope, string pProfileName, string pDeviceName);

        [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern bool WcsDisassociateColorProfileFromDevice(uint scope, string pProfileName, string pDeviceName);

        [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern bool WcsSetUsePerUserProfiles(string device, uint deviceClass, bool enabled);

        [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern bool WcsSetDefaultColorProfile(uint scope, string device, uint type, uint subtype,
            uint profileId, string profile);

        [DllImport("mscms.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool WcsGetDefaultColorProfile(uint scope, string device, uint type, uint subtype,
            uint profileId, uint bufferBytes, StringBuilder profile);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public uint StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool EnumDisplayDevicesW(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

        private const uint WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER = 1;
        private const uint DISPLAY_DEVICE_ACTIVE = 1;
        private const uint CLASS_MONITOR = 0x6D6E7472;
        private const uint CPT_ICC = 0;
        private const uint CPST_NONE = 4;
        private const string ColorProfileName = "PN8007QB1_2_cal.icm";

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public uint dmFields;
            public int dmPositionX, dmPositionY;
            public uint dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int EnumDisplaySettings(string? dev, int mode, ref DEVMODE dm);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsEx(string? dev, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr lp);

        private const int ENUM_CURRENT_SETTINGS = -1;
        private const uint DM_DISPLAYFREQUENCY = 0x400000;
        private const uint CDS_UPDATEREGISTRY = 0x01;

        public static uint GetCurrentRefreshHz()
        {
            var dm = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
            return EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref dm) != 0 ? dm.dmDisplayFrequency : 0;
        }

        internal static (uint Current, uint Max, uint Lower, bool Has60) GetRefreshRates()
        {
            var current = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
            if (EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref current) == 0)
                return default;

            uint max = current.dmDisplayFrequency;
            var available = new HashSet<uint> { max };
            var mode = new DEVMODE { dmSize = current.dmSize };
            for (int i = 0; EnumDisplaySettings(null, i, ref mode) != 0; i++)
            {
                if (mode.dmPelsWidth != current.dmPelsWidth || mode.dmPelsHeight != current.dmPelsHeight ||
                    mode.dmBitsPerPel != current.dmBitsPerPel || mode.dmDisplayFlags != current.dmDisplayFlags)
                    continue;
                max = Math.Max(max, mode.dmDisplayFrequency);
                available.Add(mode.dmDisplayFrequency);
            }
            return (current.dmDisplayFrequency, max, ChooseLowerRefreshRate(max, available), available.Contains(60));
        }

        internal static uint ChooseLowerRefreshRate(uint max, IReadOnlySet<uint> available)
        {
            uint half = max / 2;
            if (half > 0 && max % 2 == 0 && available.Contains(half))
                return half;
            return max > 60 && available.Contains(60) ? 60u : 0;
        }

        public static bool SetRefreshHz(uint hz)
        {
            var dm = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
            if (EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref dm) == 0) return false;
            if (dm.dmDisplayFrequency == hz) return true;
            dm.dmDisplayFrequency = hz;
            dm.dmFields = DM_DISPLAYFREQUENCY;
            return ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero) == 0;
        }

        public static string? FindActiveDisplayEnumPath()
        {
            // Prefer internal panel (Internal = 0x80000000, eDP = 11, LVDS = 6)
            try
            {
                using var qConn = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, VideoOutputTechnology, Active FROM WmiMonitorConnectionParams WHERE Active = True");
                foreach (ManagementObject o in qConn.Get())
                {
                    uint tech = Convert.ToUInt32(o["VideoOutputTechnology"] ?? 0);
                    if (tech != 0x80000000u && tech != 11u && tech != 6u) continue;
                    string? inst = o["InstanceName"]?.ToString();
                    if (string.IsNullOrWhiteSpace(inst)) continue;
                    inst = Regex.Replace(inst, @"_[0-9]+$", "");
                    string rel = $@"SYSTEM\CurrentControlSet\Enum\{inst}\Device Parameters";
                    using var k = Registry.LocalMachine.OpenSubKey(rel);
                    if (k?.GetValue("EDID") != null) return rel;
                }
            }
            catch { }

            try
            {
                using var q = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, Active FROM WmiMonitorID WHERE Active = True");
                foreach (ManagementObject o in q.Get())
                {
                    string? inst = o["InstanceName"]?.ToString();
                    if (inst == null || !inst.StartsWith(@"DISPLAY\CSW0801\", StringComparison.OrdinalIgnoreCase)) continue;
                    inst = Regex.Replace(inst, @"_[0-9]+$", "");
                    string rel = $@"SYSTEM\CurrentControlSet\Enum\{inst}\Device Parameters";
                    using var k = Registry.LocalMachine.OpenSubKey(rel);
                    if (k?.GetValue("EDID") != null) return rel;
                }
            }
            catch { }

            return null;
        }

        private sealed class EdidBackup
        {
            public int Version { get; set; }
            public string EnumPath { get; set; } = "";
            public string? Driver { get; set; }
            public bool HadDeviceOverride { get; set; }
            public string? DeviceBlock0 { get; set; }
            public string? DeviceBlock1 { get; set; }
            public bool HadDriverOverride { get; set; }
            public string? DriverBlock0 { get; set; }
            public string? DriverBlock1 { get; set; }
            // Legacy v1 fields (from fc43808)
            public string? OrigBlock0 { get; set; }
            public string? OrigBlock1 { get; set; }
        }

        private static readonly string EdidBackupPath = Path.Combine(HubSettings.Dir, "edid-backup.json");
        private static readonly Regex ValidEnumPathRx = new(@"^SYSTEM\\CurrentControlSet\\Enum\\DISPLAY\\[A-Za-z0-9_.-]+\\[A-Za-z0-9_&.-]+\\Device Parameters$", RegexOptions.Compiled);
        private static readonly Regex ValidDriverRx = new(@"^\{4d36e96e-e325-11ce-bfc1-08002be10318\}\\[0-9]{4}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static bool IsValidEdidBlock(string? b64)
        {
            if (string.IsNullOrEmpty(b64)) return true;
            try
            {
                byte[] raw = Convert.FromBase64String(b64);
                return raw.Length >= 128 && raw.Length % 128 == 0;
            }
            catch { return false; }
        }

        private static (bool Ok, EdidBackup? Backup, bool IsLegacyV1, string? Error) TryLoadBackup(string? expectedEnumPath)
        {
            if (!File.Exists(EdidBackupPath))
                return (false, null, false, "EDID backup file not found; refusing to proceed.");

            string json;
            EdidBackup? backup;
            bool hasOrigProp, hasHadDevProp, hasHadDrvProp;
            try
            {
                json = File.ReadAllText(EdidBackupPath);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return (false, null, false, "EDID backup file has invalid JSON structure.");
                hasOrigProp = root.TryGetProperty("OrigBlock0", out _) || root.TryGetProperty("OrigBlock1", out _);
                hasHadDevProp = root.TryGetProperty("HadDeviceOverride", out _);
                hasHadDrvProp = root.TryGetProperty("HadDriverOverride", out _);
                backup = JsonSerializer.Deserialize<EdidBackup>(json);
            }
            catch
            {
                return (false, null, false, "EDID backup file is corrupted; refusing to proceed.");
            }

            if (backup == null || !ValidEnumPathRx.IsMatch(backup.EnumPath) ||
                (!string.IsNullOrEmpty(backup.Driver) && !ValidDriverRx.IsMatch(backup.Driver)))
            {
                return (false, null, false, "EDID backup file failed path validation.");
            }

            if (expectedEnumPath != null &&
                !backup.EnumPath.Equals(expectedEnumPath, StringComparison.OrdinalIgnoreCase))
            {
                return (false, null, false, "Existing EDID backup belongs to a different display.");
            }

            bool isSplitFormat = backup.Version == 2 || (backup.Version == 0 && (hasHadDevProp || hasHadDrvProp));
            bool isLegacyV1 = !isSplitFormat && backup.Version == 0 && hasOrigProp;
            if (!isSplitFormat && !isLegacyV1)
                return (false, null, false, "Unrecognized EDID backup format.");

            if (!IsValidEdidBlock(backup.DeviceBlock0) || !IsValidEdidBlock(backup.DeviceBlock1) ||
                !IsValidEdidBlock(backup.DriverBlock0) || !IsValidEdidBlock(backup.DriverBlock1) ||
                !IsValidEdidBlock(backup.OrigBlock0) || !IsValidEdidBlock(backup.OrigBlock1))
            {
                return (false, null, false, "EDID backup blocks failed validation.");
            }

            return (true, backup, isLegacyV1, null);
        }

        private static readonly byte[] CustomTimings = [0xA9, 0x3C, 0xA9, 0, 0xA1, 0x3C, 0xA1, 0];

        public static bool IsCustomResolutionInstalled()
        {
            try
            {
                string? devParams = FindActiveDisplayEnumPath();
                if (devParams == null) return false;
                using var k = Registry.LocalMachine.OpenSubKey(devParams + @"\EDID_OVERRIDE");
                return k?.GetValue("0") is byte[] block && block.Length == 128 &&
                    block.AsSpan(38, CustomTimings.Length).SequenceEqual(CustomTimings);
            }
            catch { return false; }
        }

        public static bool CanRemoveCustomResolutions() => File.Exists(EdidBackupPath) || FindResolutionPackOverride() != null;

        private static EdidBackup? FindResolutionPackOverride()
        {
            try
            {
                string? device = FindActiveDisplayEnumPath();
                if (device == null || !device.Contains(@"\DISPLAY\CSW0801\", StringComparison.OrdinalIgnoreCase))
                    return null;

                using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("ClawHub.Assets.edid_custom.bin");
                if (resource == null || resource.Length != 256) return null;
                byte[] edid = new byte[256];
                resource.ReadExactly(edid);

                bool Matches(string path)
                {
                    using var key = Registry.LocalMachine.OpenSubKey(path + @"\EDID_OVERRIDE");
                    return key?.GetValue("0") is byte[] first && key.GetValue("1") is byte[] second &&
                        first.AsSpan().SequenceEqual(edid.AsSpan(0, 128)) &&
                        second.AsSpan().SequenceEqual(edid.AsSpan(128, 128));
                }

                using var devKey = Registry.LocalMachine.OpenSubKey(device[..^@"\Device Parameters".Length]);
                string? driver = devKey?.GetValue("Driver") as string;
                bool deviceMatches = Matches(device);
                bool driverMatches = driver != null && ValidDriverRx.IsMatch(driver) &&
                    Matches($@"SYSTEM\CurrentControlSet\Control\Class\{driver}");
                return deviceMatches || driverMatches
                    ? new EdidBackup { EnumPath = device, Driver = driverMatches ? driver : null,
                        HadDeviceOverride = deviceMatches, HadDriverOverride = driverMatches }
                    : null;
            }
            catch { return null; }
        }

        public static (bool Ok, string Message) InstallCustomResolutions()
        {
            string? devParams = FindActiveDisplayEnumPath();
            if (string.IsNullOrEmpty(devParams) || !ValidEnumPathRx.IsMatch(devParams))
                return (false, "Active internal display EDID not found.");

            // Validate existing backup or create a verified v2 backup before touching registry
            bool createdBackupNow = false;
            EdidBackup? createdBackupObj = null;
            string? monitorDriver;
            if (File.Exists(EdidBackupPath))
            {
                var (ok, savedBackup, isLegacyV1, err) = TryLoadBackup(devParams);
                if (!ok) return (false, err!);
                if (isLegacyV1)
                    return (false, "Legacy v1 EDID backup lacks driver branch snapshot. Run Remove first, then Install again.");
                monitorDriver = savedBackup!.Driver;
            }
            else
            {
                if (FindResolutionPackOverride() != null)
                    return (false, "Remove the existing Resolution Pack override before installing again.");
                try
                {
                    string devNode = devParams.Substring(0, devParams.Length - @"\Device Parameters".Length);
                    using var devNodeKey = Registry.LocalMachine.OpenSubKey(devNode);
                    string? driver = devNodeKey?.GetValue("Driver")?.ToString();
                    if (driver != null && !ValidDriverRx.IsMatch(driver)) driver = null;
                    monitorDriver = driver;

                    using var devOv = Registry.LocalMachine.OpenSubKey(devParams + @"\EDID_OVERRIDE");
                    using var drvOv = driver != null
                        ? Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Class\{driver}\EDID_OVERRIDE")
                        : null;

                    var backup = new EdidBackup
                    {
                        Version = 2,
                        EnumPath = devParams,
                        Driver = driver,
                        HadDeviceOverride = devOv != null,
                        DeviceBlock0 = devOv?.GetValue("0") is byte[] db0 ? Convert.ToBase64String(db0) : null,
                        DeviceBlock1 = devOv?.GetValue("1") is byte[] db1 ? Convert.ToBase64String(db1) : null,
                        HadDriverOverride = drvOv != null,
                        DriverBlock0 = drvOv?.GetValue("0") is byte[] rb0 ? Convert.ToBase64String(rb0) : null,
                        DriverBlock1 = drvOv?.GetValue("1") is byte[] rb1 ? Convert.ToBase64String(rb1) : null
                    };
                    Directory.CreateDirectory(HubSettings.Dir);
                    string tmpBackup = EdidBackupPath + $".{Guid.NewGuid():N}.tmp";
                    File.WriteAllText(tmpBackup, JsonSerializer.Serialize(backup));
                    try { File.Move(tmpBackup, EdidBackupPath); }
                    finally { File.Delete(tmpBackup); }
                    createdBackupNow = true;
                    createdBackupObj = backup;
                    var (ok, _, _, err) = TryLoadBackup(devParams);
                    if (!ok)
                    {
                        try { File.Delete(EdidBackupPath); } catch { }
                        return (false, err!);
                    }
                }
                catch (Exception ex)
                {
                    return (false, $"Failed to write EDID backup: {ex.Message}");
                }
            }

            string escDp = devParams.Replace("'", "''");
            string script = $$"""
$ErrorActionPreference = 'Stop'
$dp = "HKLM:\{{escDp}}"
if (-not (Test-Path $dp)) { throw "Target display EDID not found" }

$orig = (Get-ItemProperty -Path $dp).EDID
if (-not $orig -or $orig.Length -lt 128) { throw "Invalid EDID length" }

$mod = [byte[]]$orig.Clone()
# Inject Standard Timings: 1600x1000@120Hz, 1600x1000@60Hz, 1536x960@120Hz, 1536x960@60Hz
$mod[38] = 0xA9; $mod[39] = 0x3C
$mod[40] = 0xA9; $mod[41] = 0x00
$mod[42] = 0xA1; $mod[43] = 0x3C
$mod[44] = 0xA1; $mod[45] = 0x00
$sum = 0; for ($i = 0; $i -lt 127; $i++) { $sum += $mod[$i] }
$mod[127] = [byte]((256 - ($sum % 256)) % 256)

$ov1 = Join-Path $dp "EDID_OVERRIDE"
if (-not (Test-Path $ov1)) { New-Item -Path $ov1 -Force | Out-Null }
Set-ItemProperty -Path $ov1 -Name "0" -Value $mod[0..127] -Type Binary
if ($mod.Length -ge 256) { Set-ItemProperty -Path $ov1 -Name "1" -Value $mod[128..255] -Type Binary }
else { Remove-ItemProperty -Path $ov1 -Name "1" -ErrorAction SilentlyContinue }

$driver = "{{monitorDriver}}"
if ($driver) {
    $ov2 = "HKLM:\SYSTEM\CurrentControlSet\Control\Class\$driver\EDID_OVERRIDE"
    if (-not (Test-Path $ov2)) { New-Item -Path $ov2 -Force | Out-Null }
    Set-ItemProperty -Path $ov2 -Name "0" -Value $mod[0..127] -Type Binary
    if ($mod.Length -ge 256) { Set-ItemProperty -Path $ov2 -Name "1" -Value $mod[128..255] -Type Binary }
    else { Remove-ItemProperty -Path $ov2 -Name "1" -ErrorAction SilentlyContinue }
}

""";
            var res = RunElevatedPowerShell(script, Lang.S("ResInstallOk"));
            if (!res.Ok && res.Message != Lang.S("TimeoutErr") && createdBackupNow && createdBackupObj != null)
            {
                // Only remove the new backup if registry was NOT modified (e.g. UAC cancelled);
                // if registry already has our changes (e.g. pnputil failed), keep the backup for rollback.
                bool devUnchanged = VerifyEdidBranchState(
                    createdBackupObj.EnumPath + @"\EDID_OVERRIDE",
                    createdBackupObj.HadDeviceOverride,
                    createdBackupObj.DeviceBlock0 ?? "",
                    createdBackupObj.DeviceBlock1 ?? "");
                bool drvUnchanged = string.IsNullOrEmpty(createdBackupObj.Driver) || VerifyEdidBranchState(
                    $@"SYSTEM\CurrentControlSet\Control\Class\{createdBackupObj.Driver}\EDID_OVERRIDE",
                    createdBackupObj.HadDriverOverride,
                    createdBackupObj.DriverBlock0 ?? "",
                    createdBackupObj.DriverBlock1 ?? "");
                if (devUnchanged && drvUnchanged)
                {
                    try { if (File.Exists(EdidBackupPath)) File.Delete(EdidBackupPath); } catch { }
                }
            }
            if (res.Ok)
            {
                using var physical = Registry.LocalMachine.OpenSubKey(devParams);
                if (physical?.GetValue("EDID") is not byte[] edid || edid.Length < 128)
                    return (false, "The physical EDID could not be read for verification.");
                CustomTimings.CopyTo(edid, 38);
                int checksum = 0;
                for (int i = 0; i < 127; i++) checksum += edid[i];
                edid[127] = (byte)((256 - checksum % 256) % 256);
                string b0 = Convert.ToBase64String(edid, 0, 128);
                string b1 = edid.Length >= 256 ? Convert.ToBase64String(edid, 128, 128) : "";
                if (!VerifyEdidBranchState(devParams + @"\EDID_OVERRIDE", true, b0, b1) ||
                    (monitorDriver != null && !VerifyEdidBranchState(
                        $@"SYSTEM\CurrentControlSet\Control\Class\{monitorDriver}\EDID_OVERRIDE", true, b0, b1)))
                    return (false, "The override could not be verified. The backup was kept.");
            }
            return res;
        }

        public static (bool Ok, string Message) RemoveCustomResolutions()
        {
            var (valid, backup, isLegacyV1, err) = TryLoadBackup(null);
            bool legacyPack = !File.Exists(EdidBackupPath);
            if (legacyPack) backup = FindResolutionPackOverride();
            if (backup == null || (!valid && !legacyPack))
                return (false, err!);

            string escDp = backup.EnumPath.Replace("'", "''");
            string escDrv = (backup.Driver ?? "").Replace("'", "''");
            bool hasLegacyOrig = !string.IsNullOrEmpty(backup.OrigBlock0) || !string.IsNullOrEmpty(backup.OrigBlock1);
            bool hadDev = isLegacyV1 ? hasLegacyOrig : backup.HadDeviceOverride;
            bool hadDrv = !isLegacyV1 && backup.HadDriverOverride;
            string db0 = (isLegacyV1 ? backup.OrigBlock0 : backup.DeviceBlock0) ?? "";
            string db1 = (isLegacyV1 ? backup.OrigBlock1 : backup.DeviceBlock1) ?? "";
            string rb0 = (!isLegacyV1 ? backup.DriverBlock0 : null) ?? "";
            string rb1 = (!isLegacyV1 ? backup.DriverBlock1 : null) ?? "";
            bool skipDriverBranch = isLegacyV1;

            string script = $$"""
$ErrorActionPreference = 'Stop'
$dp = "HKLM:\{{escDp}}"
$ov1 = Join-Path $dp "EDID_OVERRIDE"

function Restore-Or-Remove($ovPath, [bool]$hadPrev, [string]$b0, [string]$b1) {
    if ($hadPrev) {
        if (-not (Test-Path $ovPath)) { New-Item -Path $ovPath -Force | Out-Null }
        if ($b0 -ne "") { Set-ItemProperty -Path $ovPath -Name "0" -Value ([Convert]::FromBase64String($b0)) -Type Binary -ErrorAction Stop }
        elseif ($null -ne (Get-ItemProperty -Path $ovPath -Name "0" -ErrorAction SilentlyContinue)) { Remove-ItemProperty -Path $ovPath -Name "0" -ErrorAction Stop }
        if ($b1 -ne "") { Set-ItemProperty -Path $ovPath -Name "1" -Value ([Convert]::FromBase64String($b1)) -Type Binary -ErrorAction Stop }
        elseif ($null -ne (Get-ItemProperty -Path $ovPath -Name "1" -ErrorAction SilentlyContinue)) { Remove-ItemProperty -Path $ovPath -Name "1" -ErrorAction Stop }
    } elseif (Test-Path $ovPath) {
        Remove-Item -Path $ovPath -Recurse -Force -ErrorAction Stop
    }
}

if ({{(!legacyPack || hadDev ? "$true" : "$false")}}) {
    Restore-Or-Remove $ov1 {{(hadDev ? "$true" : "$false")}} "{{db0}}" "{{db1}}"
}
if ("{{escDrv}}" -ne "" -and -not {{(skipDriverBranch ? "$true" : "$false")}}) {
    Restore-Or-Remove "HKLM:\SYSTEM\CurrentControlSet\Control\Class\{{escDrv}}\EDID_OVERRIDE" {{(hadDrv ? "$true" : "$false")}} "{{rb0}}" "{{rb1}}"
}

""";
            var res = RunElevatedPowerShell(script, Lang.S("ResRemoveOk"));
            if (!res.Ok) return res;

            // Verify registry post-state before deleting backup
            if (((!legacyPack || hadDev) && !VerifyEdidBranchState(backup.EnumPath + @"\EDID_OVERRIDE", hadDev, db0, db1)) ||
                (!skipDriverBranch && !string.IsNullOrEmpty(backup.Driver) &&
                 !VerifyEdidBranchState($@"SYSTEM\CurrentControlSet\Control\Class\{backup.Driver}\EDID_OVERRIDE", hadDrv, rb0, rb1)))
            {
                return (false, "Rollback script finished, but registry state did not match expected backup; keeping backup file.");
            }

            try { if (File.Exists(EdidBackupPath)) File.Delete(EdidBackupPath); } catch { }
            return res;
        }

        private static bool VerifyEdidBranchState(string relKey, bool hadPrev, string b0, string b1)
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(relKey);
                if (!hadPrev) return k == null;
                if (k == null) return false;
                if (!string.IsNullOrEmpty(b0))
                {
                    if (k.GetValue("0") is not byte[] cur0 || !cur0.AsSpan().SequenceEqual(Convert.FromBase64String(b0))) return false;
                }
                else if (k.GetValue("0") != null) return false;

                if (!string.IsNullOrEmpty(b1))
                {
                    if (k.GetValue("1") is not byte[] cur1 || !cur1.AsSpan().SequenceEqual(Convert.FromBase64String(b1))) return false;
                }
                else if (k.GetValue("1") != null) return false;
                return true;
            }
            catch { return false; }
        }

        public static bool IsColorProfileRegistered()
        {
            try
            {
                var icm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"spool\drivers\color", ColorProfileName);
                return File.Exists(icm);
            }
            catch { return false; }
        }

        public static bool IsColorProfileInstalled()
        {
            string? device = FindCalibratedMonitor();
            var profile = new StringBuilder(1024);
            return device != null &&
                WcsGetDefaultColorProfile(WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER, device, CPT_ICC, CPST_NONE, 0,
                    (uint)(profile.Capacity * sizeof(char)), profile) &&
                string.Equals(Path.GetFileName(profile.ToString()), ColorProfileName, StringComparison.OrdinalIgnoreCase);
        }

        private static string? FindCalibratedMonitor()
        {
            var adapter = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            for (uint i = 0; EnumDisplayDevicesW(null, i, ref adapter, 0); i++)
            {
                if ((adapter.StateFlags & DISPLAY_DEVICE_ACTIVE) == 0) continue;
                var monitor = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                for (uint j = 0; EnumDisplayDevicesW(adapter.DeviceName, j, ref monitor, 0); j++)
                {
                    if ((monitor.StateFlags & DISPLAY_DEVICE_ACTIVE) != 0 &&
                        monitor.DeviceID.StartsWith(@"MONITOR\CSW0801\", StringComparison.OrdinalIgnoreCase))
                        return string.IsNullOrWhiteSpace(monitor.DeviceKey) ? null : monitor.DeviceKey;
                }
            }
            return null;
        }

        public static (bool Ok, string Message) ApplyColorProfile6500K()
        {
            try
            {
                string? device = FindCalibratedMonitor();
                if (device == null) return (false, "The CSW0801 display for the 6500K profile was not found.");
                if (!IsColorProfileRegistered())
                {
                    var installed = ChangeColorProfileRegistration(install: true);
                    if (!installed.Ok) return installed;
                }

                const uint scope = WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER;
                if (!WcsSetUsePerUserProfiles(device, CLASS_MONITOR, true))
                    return ColorProfileApiError(nameof(WcsSetUsePerUserProfiles));
                if (!WcsAssociateColorProfileWithDevice(scope, ColorProfileName, device))
                    return ColorProfileApiError(nameof(WcsAssociateColorProfileWithDevice));
                if (!WcsSetDefaultColorProfile(scope, device, CPT_ICC, CPST_NONE, 0, ColorProfileName))
                    return ColorProfileApiError(nameof(WcsSetDefaultColorProfile));

                return IsColorProfileInstalled() ? (true, Lang.S("ColorApplyOk")) :
                    (false, "Windows did not report the 6500K profile as the display default.");
            }
            catch (Exception ex) { return (false, ex.Message); }
        }

        private static (bool Ok, string Message) ColorProfileApiError(string operation)
        {
            int error = Marshal.GetLastWin32Error();
            return (false, $"{operation} ({error}): {new Win32Exception(error).Message}");
        }

        public static (bool Ok, string Message) RestoreColorProfile()
        {
            try
            {
                if (!IsColorProfileRegistered()) return (true, Lang.S("ColorRemoveOk"));

                string? device = FindCalibratedMonitor();
                if (device != null && !WcsDisassociateColorProfileFromDevice(
                    WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER, ColorProfileName, device) && IsColorProfileInstalled())
                    return (false, "Windows could not remove the current 6500K display association.");

                return ChangeColorProfileRegistration(install: false);
            }
            catch (Exception ex) { return (false, ex.Message); }
        }

        private static (bool Ok, string Message) ChangeColorProfileRegistration(bool install)
        {
            string? executable = Environment.ProcessPath;
            if (executable == null) return (false, Lang.S("UacFail"));
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
                start.Arguments = $"\"{Assembly.GetExecutingAssembly().Location}\" ";
            start.Arguments += install ? "--install-color-profile" : "--uninstall-color-profile";
            using var worker = Process.Start(start);
            if (worker == null) return (false, Lang.S("UacFail"));
            if (!worker.WaitForExit(30000)) return (false, Lang.S("TimeoutErr"));
            if (worker.ExitCode != 0) return (false, new Win32Exception(worker.ExitCode).Message);
            if (IsColorProfileRegistered() != install)
                return (false, "Windows did not change the color profile registration as requested.");
            return (true, Lang.S(install ? "ColorApplyOk" : "ColorRemoveOk"));
        }

        internal static int RegisterColorProfileElevated(bool install)
        {
            if (!install)
                return UninstallColorProfileW(null, ColorProfileName, true) ? 0 : Marshal.GetLastWin32Error();

            using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream($"ClawHub.Assets.{ColorProfileName}");
            if (resource == null) return 2;
            var directory = Directory.CreateTempSubdirectory("ClawHub-color-");
            string file = Path.Combine(directory.FullName, ColorProfileName);
            try
            {
                using (var output = File.Create(file)) resource.CopyTo(output);
                return InstallColorProfileW(null, file) ? 0 : Marshal.GetLastWin32Error();
            }
            finally
            {
                try { File.Delete(file); directory.Delete(); } catch (IOException) { }
            }
        }

        private static (bool Ok, string Message) RunElevatedPowerShell(string script, string successMsg)
        {
            string? tmp = null;
            bool stillRunning = false;
            try
            {
                tmp = Path.Combine(Path.GetTempPath(), $"clawhub_{Guid.NewGuid():N}.ps1");
                File.WriteAllText(tmp, script);
                var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{tmp}\"")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using var p = Process.Start(psi);
                if (p == null) return (false, Lang.S("UacFail"));
                if (!p.WaitForExit(30000)) { stillRunning = true; return (false, Lang.S("TimeoutErr")); }
                return p.ExitCode == 0 ? (true, successMsg) : (false, Lang.F("ExitCodeErr", p.ExitCode));
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
            finally
            {
                if (!stillRunning && tmp != null) { try { File.Delete(tmp); } catch { } }
            }
        }
    }
}
