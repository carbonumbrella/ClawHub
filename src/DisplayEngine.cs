using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ClawHub
{
    public static class DisplayEngine
    {
        [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool InstallColorProfileW(string? pMachineName, string pProfileName);

        [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool UninstallColorProfileW(string? pMachineName, string pProfileName, bool bDeleteFile);

        [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool WcsAssociateColorProfileWithDevice(uint scope, string pProfileName, string pDeviceName);

        [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool WcsDisassociateColorProfileFromDevice(uint scope, string pProfileName, string pDeviceName);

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

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplayDevicesW(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

        private const uint WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER = 1;
        private const uint DISPLAY_DEVICE_PRIMARY_DEVICE = 0x4;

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
                using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY");
                if (root == null) return null;
                foreach (string model in root.GetSubKeyNames())
                {
                    using var mk = root.OpenSubKey(model);
                    if (mk == null) continue;
                    foreach (string inst in mk.GetSubKeyNames())
                    {
                        string rel = $@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{model}\{inst}\Device Parameters";
                        using var dp = Registry.LocalMachine.OpenSubKey(rel);
                        if (dp?.GetValue("EDID") != null) return rel;
                    }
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

        public static bool IsCustomResolutionInstalled()
        {
            try
            {
                string? devParams = FindActiveDisplayEnumPath();
                if (devParams == null) return false;
                using var k = Registry.LocalMachine.OpenSubKey(devParams + @"\EDID_OVERRIDE");
                return k?.GetValue("0") != null;
            }
            catch { return false; }
        }

        public static (bool Ok, string Message) InstallCustomResolutions()
        {
            string? devParams = FindActiveDisplayEnumPath();
            if (string.IsNullOrEmpty(devParams) || !ValidEnumPathRx.IsMatch(devParams))
                return (false, "Active internal display EDID not found.");

            // Validate existing backup or create a verified v2 backup before touching registry
            bool createdBackupNow = false;
            EdidBackup? createdBackupObj = null;
            if (File.Exists(EdidBackupPath))
            {
                var (ok, _, isLegacyV1, err) = TryLoadBackup(devParams);
                if (!ok) return (false, err!);
                if (isLegacyV1)
                    return (false, "Legacy v1 EDID backup lacks driver branch snapshot. Run Remove first, then Install again.");
            }
            else
            {
                try
                {
                    string devNode = devParams.Substring(0, devParams.Length - @"\Device Parameters".Length);
                    using var devNodeKey = Registry.LocalMachine.OpenSubKey(devNode);
                    string? driver = devNodeKey?.GetValue("Driver")?.ToString();
                    if (driver != null && !ValidDriverRx.IsMatch(driver)) driver = null;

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
                    File.Move(tmpBackup, EdidBackupPath, true);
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

$driver = (Get-ItemProperty -Path (Split-Path $dp -Parent) -ErrorAction SilentlyContinue).Driver
if ($driver) {
    $ov2 = "HKLM:\SYSTEM\CurrentControlSet\Control\Class\$driver\EDID_OVERRIDE"
    if (-not (Test-Path $ov2)) { New-Item -Path $ov2 -Force | Out-Null }
    Set-ItemProperty -Path $ov2 -Name "0" -Value $mod[0..127] -Type Binary
    if ($mod.Length -ge 256) { Set-ItemProperty -Path $ov2 -Name "1" -Value $mod[128..255] -Type Binary }
}

$gpus = @(Get-PnpDevice -Class Display -ErrorAction Stop | Where-Object { $_.Status -eq "OK" })
$gpu = $gpus | Where-Object { $_.InstanceId -like 'PCI\VEN_8086*' } | Select-Object -First 1
if (-not $gpu) { $gpu = $gpus | Select-Object -First 1 }
if (-not $gpu) { throw "Active display adapter not found" }
pnputil /restart-device "$($gpu.InstanceId)" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "pnputil /restart-device failed ($LASTEXITCODE)" }
""";
            var res = RunElevatedPowerShell(script, Lang.S("ResInstallOk"));
            if (!res.Ok && createdBackupNow && createdBackupObj != null)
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
            return res;
        }

        public static (bool Ok, string Message) RemoveCustomResolutions()
        {
            var (valid, backup, isLegacyV1, err) = TryLoadBackup(null);
            if (!valid || backup == null)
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

Restore-Or-Remove $ov1 {{(hadDev ? "$true" : "$false")}} "{{db0}}" "{{db1}}"
if ("{{escDrv}}" -ne "" -and -not {{(skipDriverBranch ? "$true" : "$false")}}) {
    Restore-Or-Remove "HKLM:\SYSTEM\CurrentControlSet\Control\Class\{{escDrv}}\EDID_OVERRIDE" {{(hadDrv ? "$true" : "$false")}} "{{rb0}}" "{{rb1}}"
}

$gpus = @(Get-PnpDevice -Class Display -ErrorAction Stop | Where-Object { $_.Status -eq "OK" })
$gpu = $gpus | Where-Object { $_.InstanceId -like 'PCI\VEN_8086*' } | Select-Object -First 1
if (-not $gpu) { $gpu = $gpus | Select-Object -First 1 }
if (-not $gpu) { throw "Active display adapter not found" }
pnputil /restart-device "$($gpu.InstanceId)" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "pnputil /restart-device failed ($LASTEXITCODE)" }
""";
            var res = RunElevatedPowerShell(script, Lang.S("ResRemoveOk"));
            if (!res.Ok) return res;

            // Verify registry post-state before deleting backup
            if (!VerifyEdidBranchState(backup.EnumPath + @"\EDID_OVERRIDE", hadDev, db0, db1) ||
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

        public static bool IsColorProfileInstalled()
        {
            try
            {
                var icm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"spool\drivers\color\PN8007QB1_2_cal.icm");
                return File.Exists(icm);
            }
            catch { return false; }
        }

        private static string? GetPrimaryMonitorDeviceName()
        {
            var adapter = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            for (uint i = 0; EnumDisplayDevicesW(null, i, ref adapter, 0); i++)
            {
                if ((adapter.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) == 0) continue;
                var mon = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                if (EnumDisplayDevicesW(adapter.DeviceName, 0, ref mon, 0) && !string.IsNullOrWhiteSpace(mon.DeviceName))
                    return mon.DeviceName;
                return adapter.DeviceName;
            }
            return null;
        }

        public static (bool Ok, string Message) ApplyColorProfile6500K()
        {
            var icm = ExtractResource("ClawHub.Assets.PN8007QB1_2_cal.icm", "PN8007QB1_2_cal.icm");
            if (icm == null) return (false, Lang.S("ColorMissing"));
            try
            {
                if (!InstallColorProfileW(null, icm))
                    return (false, new Win32Exception(Marshal.GetLastWin32Error()).Message);

                var installedIcm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"spool\drivers\color\PN8007QB1_2_cal.icm");
                string? dev = GetPrimaryMonitorDeviceName();
                if (dev == null || !WcsAssociateColorProfileWithDevice(WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER, installedIcm, dev))
                {
                    int err = Marshal.GetLastWin32Error();
                    string detail = err != 0 ? new Win32Exception(err).Message : "Primary monitor not found";
                    if (File.Exists(installedIcm)) UninstallColorProfileW(null, installedIcm, true);
                    return (false, detail);
                }
                return (true, Lang.S("ColorApplyOk"));
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
            finally
            {
                try { File.Delete(icm); } catch { }
            }
        }

        public static (bool Ok, string Message) RestoreColorProfile()
        {
            try
            {
                var icm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"spool\drivers\color\PN8007QB1_2_cal.icm");
                if (File.Exists(icm))
                {
                    string? dev = GetPrimaryMonitorDeviceName();
                    if (dev != null)
                        WcsDisassociateColorProfileFromDevice(WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER, icm, dev);
                    if (!UninstallColorProfileW(null, icm, true))
                        return (false, new Win32Exception(Marshal.GetLastWin32Error()).Message);
                }
                return (true, Lang.S("ColorRemoveOk"));
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        private static string? ExtractResource(string resName, string fileName)
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resName);
            if (s == null) return null;
            var outPath = Path.Combine(Path.GetTempPath(), "ClawHub_" + fileName);
            using var fs = File.Create(outPath);
            s.CopyTo(fs);
            return outPath;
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
