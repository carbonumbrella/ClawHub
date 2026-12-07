using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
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
            string script = """
$ErrorActionPreference = 'Stop'
$active = Get-CimInstance -Namespace root\wmi -ClassName WmiMonitorID -ErrorAction SilentlyContinue | Where-Object { $_.Active -eq $true } | Select-Object -First 1
if ($active) {
    $inst = $active.InstanceName -replace '_[0-9]+$', ''
    $dp = "HKLM:\SYSTEM\CurrentControlSet\Enum\$inst\Device Parameters"
} else {
    $dp = (Get-ChildItem "HKLM:\SYSTEM\CurrentControlSet\Enum\DISPLAY" -Recurse -ErrorAction SilentlyContinue | Where-Object { $_.Property -contains "EDID" } | Select-Object -First 1).PSPath
}
if (-not $dp -or -not (Test-Path $dp)) { throw "Active display EDID not found" }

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

$gpu = Get-PnpDevice -Class Display -ErrorAction SilentlyContinue | Where-Object { $_.Status -eq "OK" } | Select-Object -First 1
if ($gpu) { pnputil /restart-device "$($gpu.InstanceId)" | Out-Null }
""";
            return RunElevatedPowerShell(script, Lang.S("ResInstallOk"));
        }

        public static (bool Ok, string Message) RemoveCustomResolutions()
        {
            string script = """
$ErrorActionPreference = 'Stop'
Get-ChildItem "HKLM:\SYSTEM\CurrentControlSet\Enum\DISPLAY" -Recurse -ErrorAction SilentlyContinue |
    Where-Object { $_.PSChildName -eq "EDID_OVERRIDE" } |
    ForEach-Object { Remove-Item -Path $_.PSPath -Recurse -Force -ErrorAction SilentlyContinue }
Get-ChildItem "HKLM:\SYSTEM\CurrentControlSet\Control\Class\{4d36e96e-e325-11ce-bfc1-08002be10318}" -Recurse -ErrorAction SilentlyContinue |
    Where-Object { $_.PSChildName -eq "EDID_OVERRIDE" } |
    ForEach-Object { Remove-Item -Path $_.PSPath -Recurse -Force -ErrorAction SilentlyContinue }
$gpu = Get-PnpDevice -Class Display -ErrorAction SilentlyContinue | Where-Object { $_.Status -eq "OK" } | Select-Object -First 1
if ($gpu) { pnputil /restart-device "$($gpu.InstanceId)" | Out-Null }
""";
            return RunElevatedPowerShell(script, Lang.S("ResRemoveOk"));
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

        public static (bool Ok, string Message) ApplyColorProfile6500K()
        {
            var icm = ExtractResource("ClawHub.Assets.PN8007QB1_2_cal.icm", "PN8007QB1_2_cal.icm");
            if (icm == null) return (false, Lang.S("ColorMissing"));
            try
            {
                InstallColorProfileW(null, icm);
                Process.Start(new ProcessStartInfo("colorcpl.exe") { UseShellExecute = true });
                return (true, Lang.S("ColorApplyOk"));
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        public static (bool Ok, string Message) RestoreColorProfile()
        {
            try
            {
                var icm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"spool\drivers\color\PN8007QB1_2_cal.icm");
                if (File.Exists(icm)) UninstallColorProfileW(null, icm, true);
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
            try
            {
                var tmp = Path.Combine(Path.GetTempPath(), $"clawhub_{Guid.NewGuid():N}.ps1");
                File.WriteAllText(tmp, script);
                var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{tmp}\"")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using var p = Process.Start(psi);
                if (p == null) return (false, Lang.S("UacFail"));
                if (!p.WaitForExit(30000)) return (false, Lang.S("TimeoutErr"));
                try { File.Delete(tmp); } catch { }
                return p.ExitCode == 0 ? (true, successMsg) : (false, Lang.F("ExitCodeErr", p.ExitCode));
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }
    }
}
