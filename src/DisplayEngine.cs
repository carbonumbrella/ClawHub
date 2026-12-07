using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ClawHub
{
    public static class DisplayEngine
    {
        private const string DisplayOverridePath = @"SYSTEM\CurrentControlSet\Enum\DISPLAY\CSW0801\4&8f346&1&UID8388688\Device Parameters\EDID_OVERRIDE";
        private const string ClassOverridePath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e96e-e325-11ce-bfc1-08002be10318}\0001\EDID_OVERRIDE";

        [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool InstallColorProfileW(string? pMachineName, string pProfileName);

        [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool UninstallColorProfileW(string? pMachineName, string pProfileName, bool bDeleteFile);

        public static bool IsCustomResolutionInstalled()
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(DisplayOverridePath);
                return k?.GetValue("0") != null;
            }
            catch { return false; }
        }

        public static (bool Ok, string Message) InstallCustomResolutions()
        {
            var bin = ExtractResource("ClawHub.Assets.edid_custom.bin", "edid_custom.bin");
            if (bin == null) return (false, "Не найден встроенный edid_custom.bin");

            string script = $@"
$bytes = [System.IO.File]::ReadAllBytes('{bin}')
$b0 = $bytes[0..127]
$b1 = $bytes[128..255]
foreach ($p in @('HKLM:\{DisplayOverridePath}', 'HKLM:\{ClassOverridePath}')) {{
    if (-not (Test-Path $p)) {{ New-Item -Path $p -Force | Out-Null }}
    Set-ItemProperty -Path $p -Name '0' -Value $b0 -Type Binary
    Set-ItemProperty -Path $p -Name '1' -Value $b1 -Type Binary
}}
pnputil /restart-device 'PCI\VEN_8086&DEV_64A0&SUBSYS_146C1462&REV_04\3&11583659&0&10' | Out-Null
";
            return RunElevatedPowerShell(script, "Разрешения 1600x1000 и 1536x960 установлены (EDID_OVERRIDE).");
        }

        public static (bool Ok, string Message) RemoveCustomResolutions()
        {
            string script = $@"
foreach ($p in @('HKLM:\{DisplayOverridePath}', 'HKLM:\{ClassOverridePath}')) {{
    if (Test-Path $p) {{ Remove-Item -Path $p -Recurse -Force -ErrorAction SilentlyContinue }}
}}
pnputil /restart-device 'PCI\VEN_8086&DEV_64A0&SUBSYS_146C1462&REV_04\3&11583659&0&10' | Out-Null
";
            return RunElevatedPowerShell(script, "Кастомные разрешения удалены (EDID_OVERRIDE очищен).");
        }

        public static (bool Ok, string Message) ApplyColorProfile6500K()
        {
            var icm = ExtractResource("ClawHub.Assets.PN8007QB1_2_cal.icm", "PN8007QB1_2_cal.icm");
            if (icm == null) return (false, "Не найден встроенный цветовой профиль.");
            try
            {
                InstallColorProfileW(null, icm);
                Process.Start(new ProcessStartInfo("colorcpl.exe") { UseShellExecute = true });
                return (true, "Профиль PN8007QB1_2_cal.icm установлен в систему. Выберите его в открывшемся окне «Управление цветом» по умолчанию.");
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
                return (true, "Профиль 6500K удален, восстановлен профиль по умолчанию.");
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
                if (p == null) return (false, "Не удалось запустить PowerShell с правами администратора.");
                p.WaitForExit(20000);
                try { File.Delete(tmp); } catch { }
                return p.ExitCode == 0 ? (true, successMsg) : (false, $"Ошибка выполнения (код {p.ExitCode}).");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }
    }
}
