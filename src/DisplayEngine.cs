using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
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

        private sealed record EdidBlocks(string? Block0, string? Block1)
        {
            public static readonly EdidBlocks Empty = new(null, null);
        }

        private sealed record EdidTarget(string EnumPath, string? Driver, byte[] Physical, string DriverVersion)
        {
            public string DeviceOverride => EnumPath + @"\EDID_OVERRIDE";
            public string? DriverOverride => Driver == null ? null : $@"SYSTEM\CurrentControlSet\Control\Class\{Driver}\EDID_OVERRIDE";
            public string EdidHash => Convert.ToHexString(SHA256.HashData(Physical));
        }

        private sealed class EdidBackup
        {
            public int Version { get; set; }
            public string EnumPath { get; set; } = "";
            public string? Driver { get; set; }
            public string? EdidHash { get; set; }
            public string? DriverVersion { get; set; }
            public string? DeviceBlock0 { get; set; }
            public string? DeviceBlock1 { get; set; }
            public string? DriverBlock0 { get; set; }
            public string? DriverBlock1 { get; set; }
            public string? OrigBlock0 { get; set; }
            public string? OrigBlock1 { get; set; }
        }

        private static readonly string EdidBackupPath = Path.Combine(HubSettings.Dir, "edid-backup.json");
        private static readonly Regex ValidEnumPathRx = new(@"^SYSTEM\\CurrentControlSet\\Enum\\DISPLAY\\[A-Za-z0-9_.-]+\\[A-Za-z0-9_&.-]+\\Device Parameters$", RegexOptions.Compiled);
        private static readonly Regex ValidDriverRx = new(@"^\{4d36e96e-e325-11ce-bfc1-08002be10318\}\\[0-9]{4}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly byte[] CustomTimings = [0xA9, 0x3C, 0xA9, 0, 0xA1, 0x3C, 0xA1, 0];
        private static readonly object EdidLock = new();

        private static EdidTarget? ReadEdidTarget()
        {
            var path = FindActiveDisplayEnumPath();
            if (path == null || !ValidEnumPathRx.IsMatch(path)) return null;
            using var display = Registry.LocalMachine.OpenSubKey(path);
            if (display?.GetValue("EDID") is not byte[] physical || physical.Length < 128 || physical.Length % 128 != 0)
                return null;

            using var node = Registry.LocalMachine.OpenSubKey(path[..^@"\Device Parameters".Length]);
            string? driver = node?.GetValue("Driver") as string;
            if (driver != null && !ValidDriverRx.IsMatch(driver)) return null;

            using var monitor = driver == null ? null :
                Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Class\{driver}");
            if (driver != null && monitor == null) return null;
            string version = $"{monitor?.GetValue("DriverVersion")}|{monitor?.GetValue("InfPath")}|{ReadGraphicsDriverPackage(path)}";
            return new EdidTarget(path, driver, physical, version);
        }

        private static string ReadGraphicsDriverPackage(string path)
        {
            const string enumPrefix = @"SYSTEM\CurrentControlSet\Enum\";
            const string registryPrefix = @"\Registry\Machine\";
            const uint getDeviceInterfaceName = 1;
            string instance = path[enumPrefix.Length..^@"\Device Parameters".Length].Replace('\\', '#');
            string interfacePrefix = $@"\\?\{instance}#";
            var adapter = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            for (uint i = 0; EnumDisplayDevicesW(null, i, ref adapter, 0); i++)
            {
                if ((adapter.StateFlags & DISPLAY_DEVICE_ACTIVE) == 0) continue;
                var monitor = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                for (uint j = 0; EnumDisplayDevicesW(adapter.DeviceName, j, ref monitor, getDeviceInterfaceName); j++)
                {
                    if (!monitor.DeviceID.StartsWith(interfacePrefix, StringComparison.OrdinalIgnoreCase) ||
                        !adapter.DeviceKey.StartsWith(registryPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    using var key = Registry.LocalMachine.OpenSubKey(adapter.DeviceKey[registryPrefix.Length..]);
                    return $"{key?.GetValue("DriverVersion")}|{key?.GetValue("InfPath")}";
                }
            }
            return "";
        }

        private static EdidBlocks ReadEdidBlocks(string? path)
        {
            if (path == null) return EdidBlocks.Empty;
            using var key = Registry.LocalMachine.OpenSubKey(path);
            return new EdidBlocks(EncodeEdidValue(key?.GetValue("0")), EncodeEdidValue(key?.GetValue("1")));
        }

        private static string? EncodeEdidValue(object? value) => value switch
        {
            null => null,
            byte[] bytes when bytes.Length >= 128 && bytes.Length % 128 == 0 => Convert.ToBase64String(bytes),
            _ => throw new InvalidDataException()
        };

        private static EdidBlocks ResolutionBlocks(byte[] edid)
        {
            byte[] block = edid[..128];
            CustomTimings.CopyTo(block, 38);
            int checksum = 0;
            for (int i = 0; i < 127; i++) checksum += block[i];
            block[127] = unchecked((byte)-checksum);
            return new EdidBlocks(Convert.ToBase64String(block),
                edid.Length >= 256 ? Convert.ToBase64String(edid, 128, 128) : null);
        }

        private static EdidBlocks? LegacyResolutionBlocks(EdidTarget target)
        {
            if (!target.EnumPath.Contains(@"\DISPLAY\CSW0801\", StringComparison.OrdinalIgnoreCase)) return null;
            using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("ClawHub.Assets.edid_custom.bin");
            if (resource?.Length != 256) return null;
            byte[] edid = new byte[256];
            resource.ReadExactly(edid);
            return new EdidBlocks(Convert.ToBase64String(edid, 0, 128), Convert.ToBase64String(edid, 128, 128));
        }

        private static bool IsClawHubOverride(EdidBlocks current, EdidBlocks generated, EdidBlocks? legacy) =>
            current == generated || current == legacy;

        private static bool BackupMatches(EdidBackup backup, EdidTarget target) =>
            backup.EnumPath.Equals(target.EnumPath, StringComparison.OrdinalIgnoreCase) &&
            (backup.Version == 0 && backup.Driver == null ||
                string.Equals(backup.Driver, target.Driver, StringComparison.OrdinalIgnoreCase)) &&
            (backup.Version != 3 || (backup.EdidHash == target.EdidHash && backup.DriverVersion == target.DriverVersion));

        private static EdidBackup? LoadEdidBackup(EdidTarget target, bool hasOverride)
        {
            if (!File.Exists(EdidBackupPath)) return null;
            var backup = JsonSerializer.Deserialize<EdidBackup>(File.ReadAllText(EdidBackupPath))
                ?? throw new InvalidDataException();
            if (!BackupMatches(backup, target)) return null;
            if (backup.Version == 3 || (hasOverride && backup.Version is 0 or 2)) return backup;
            return null;
        }

        private static EdidBlocks GetSavedBlocks(string? block0, string? block1) =>
            new(NormalizeSavedBlock(block0), NormalizeSavedBlock(block1));

        private static string? NormalizeSavedBlock(string? block) =>
            string.IsNullOrEmpty(block) ? null : EncodeEdidValue(Convert.FromBase64String(block));

        private static void SaveEdidBackup(EdidTarget target, EdidBlocks device, EdidBlocks driver)
        {
            if (device == EdidBlocks.Empty && driver == EdidBlocks.Empty)
            {
                File.Delete(EdidBackupPath);
                return;
            }
            var backup = new EdidBackup
            {
                Version = 3, EnumPath = target.EnumPath, Driver = target.Driver,
                EdidHash = target.EdidHash, DriverVersion = target.DriverVersion,
                DeviceBlock0 = device.Block0, DeviceBlock1 = device.Block1,
                DriverBlock0 = driver.Block0, DriverBlock1 = driver.Block1
            };
            Directory.CreateDirectory(HubSettings.Dir);
            var temporary = EdidBackupPath + $".{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(backup));
                File.Move(temporary, EdidBackupPath, overwrite: true);
            }
            finally { File.Delete(temporary); }
        }

        public static bool IsCustomResolutionInstalled() => GetCustomResolutionState().Installed;
        public static bool CanRemoveCustomResolutions() => GetCustomResolutionState().CanRemove;

        internal static (bool Installed, bool CanRemove) GetCustomResolutionState()
        {
            try
            {
                var target = ReadEdidTarget();
                if (target == null) return default;
                var generated = ResolutionBlocks(target.Physical);
                var legacy = LegacyResolutionBlocks(target);
                bool device = IsClawHubOverride(ReadEdidBlocks(target.DeviceOverride), generated, legacy);
                bool driver = IsClawHubOverride(ReadEdidBlocks(target.DriverOverride), generated, legacy);
                return (device && (target.DriverOverride == null || driver), device || driver);
            }
            catch { return default; }
        }

        public static (bool Ok, string Message) InstallCustomResolutions() => ChangeCustomResolutions(install: true);
        public static (bool Ok, string Message) RemoveCustomResolutions() => ChangeCustomResolutions(install: false);

        private static (bool Ok, string Message) ChangeCustomResolutions(bool install)
        {
            lock (EdidLock)
            {
                try
                {
                    var target = ReadEdidTarget();
                    if (target == null) return (false, Lang.S("ErrNoActiveDisplay"));
                    var generated = ResolutionBlocks(target.Physical);
                    var legacy = LegacyResolutionBlocks(target);
                    var device = ReadEdidBlocks(target.DeviceOverride);
                    var driver = ReadEdidBlocks(target.DriverOverride);
                    bool deviceOwned = IsClawHubOverride(device, generated, legacy);
                    bool driverOwned = IsClawHubOverride(driver, generated, legacy);
                    if (!install && !deviceOwned && !driverOwned)
                        return (false, Lang.S("ResNothingToRemove"));

                    var backup = LoadEdidBackup(target, deviceOwned || driverOwned);
                    var savedDevice = GetSavedBlocks(backup?.DeviceBlock0 ?? backup?.OrigBlock0,
                        backup?.DeviceBlock1 ?? backup?.OrigBlock1);
                    var savedDriver = GetSavedBlocks(backup?.DriverBlock0, backup?.DriverBlock1);
                    if (install)
                        SaveEdidBackup(target, deviceOwned ? savedDevice : device, driverOwned ? savedDriver : driver);

                    var nextDevice = install ? generated : deviceOwned ? savedDevice : device;
                    var nextDriver = target.DriverOverride == null ? EdidBlocks.Empty :
                        install ? generated : driverOwned ? savedDriver : driver;
                    var result = RunElevatedPowerShell(
                        BuildEdidScript(target, device, driver, nextDevice, nextDriver),
                        Lang.S(install ? "ResInstallOk" : "ResRemoveOk"));
                    if (!result.Ok) return result;
                    if (ReadEdidBlocks(target.DeviceOverride) != nextDevice ||
                        ReadEdidBlocks(target.DriverOverride) != nextDriver)
                        return (false, Lang.S("ResVerifyFailed"));
                    if (!install) File.Delete(EdidBackupPath);
                    return result;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException)
                {
                    return (false, Lang.S("ResEdidAccessFailed"));
                }
            }
        }

        private static string BuildEdidScript(EdidTarget target, EdidBlocks device, EdidBlocks driver,
            EdidBlocks nextDevice, EdidBlocks nextDriver)
        {
            string deviceNode = target.EnumPath[..^@"\Device Parameters".Length];
            return $$"""
$ErrorActionPreference = 'Stop'
$node = 'HKLM:\{{deviceNode}}'
$parameters = 'HKLM:\{{target.EnumPath}}'
$properties = Get-ItemProperty -LiteralPath $node
if ([string]$properties.Driver -ne '{{target.Driver}}' -or
    [Convert]::ToBase64String((Get-ItemProperty -LiteralPath $parameters).EDID) -cne '{{Convert.ToBase64String(target.Physical)}}') { exit 2 }

function Read-Block($key, $name) {
    if ($null -eq $key) { return '' }
    $value = $key.GetValue($name)
    if ($null -eq $value) { return '' }
    return [Convert]::ToBase64String($value)
}

function Write-Blocks($path, $block0, $block1) {
    if ($block0 -or $block1) {
        if (-not (Test-Path -LiteralPath $path)) { New-Item -Path $path -Force | Out-Null }
    } elseif (-not (Test-Path -LiteralPath $path)) { return }
    if ($block0) { Set-ItemProperty -LiteralPath $path -Name '0' -Value ([Convert]::FromBase64String($block0)) -Type Binary }
    elseif ($null -ne (Get-ItemProperty -LiteralPath $path -Name '0' -ErrorAction SilentlyContinue)) { Remove-ItemProperty -LiteralPath $path -Name '0' }
    if ($block1) { Set-ItemProperty -LiteralPath $path -Name '1' -Value ([Convert]::FromBase64String($block1)) -Type Binary }
    elseif ($null -ne (Get-ItemProperty -LiteralPath $path -Name '1' -ErrorAction SilentlyContinue)) { Remove-ItemProperty -LiteralPath $path -Name '1' }
    $key = Get-Item -LiteralPath $path
    try {
        $empty = $key.ValueCount -eq 0 -and $key.SubKeyCount -eq 0
    } finally { $key.Close() }
    if ($empty) { Remove-Item -LiteralPath $path }
}

$changes = @(
    @{ Path = 'HKLM:\{{target.DeviceOverride}}'; Before0 = '{{device.Block0}}'; Before1 = '{{device.Block1}}'; After0 = '{{nextDevice.Block0}}'; After1 = '{{nextDevice.Block1}}' }
{{(target.DriverOverride == null ? "" : $"    @{{ Path = 'HKLM:\\{target.DriverOverride}'; Before0 = '{driver.Block0}'; Before1 = '{driver.Block1}'; After0 = '{nextDriver.Block0}'; After1 = '{nextDriver.Block1}' }}")}}
)
foreach ($change in $changes) {
    $key = Get-Item -LiteralPath $change.Path -ErrorAction SilentlyContinue
    try {
        if ((Read-Block $key '0') -cne $change.Before0 -or (Read-Block $key '1') -cne $change.Before1) { exit 2 }
    } finally { if ($null -ne $key) { $key.Close() } }
}
$attempted = @()
try {
    foreach ($change in $changes) {
        if ($change.Before0 -ceq $change.After0 -and $change.Before1 -ceq $change.After1) { continue }
        $attempted += $change
        Write-Blocks $change.Path $change.After0 $change.After1
    }
} catch {
    foreach ($change in $attempted) {
        try { Write-Blocks $change.Path $change.Before0 $change.Before1 } catch { Write-Error $_ -ErrorAction Continue }
    }
    exit 1
}
""";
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
                return p.ExitCode switch
                {
                    0 => (true, successMsg),
                    2 => (false, Lang.S("ResDisplayChanged")),
                    _ => (false, Lang.F("ExitCodeErr", p.ExitCode))
                };
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return (false, Lang.S("ResUacCancelled"));
            }
            catch (Exception)
            {
                return (false, Lang.S("UacFail"));
            }
            finally
            {
                if (!stillRunning && tmp != null) { try { File.Delete(tmp); } catch { } }
            }
        }
    }
}
