using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ClawHub
{
    internal enum HibernateMenuState { Hidden, Shown, Blocked }

    static partial class SleepEngine
    {
        static string ActiveScheme() => WindowsPowerScheme.Active().ToString("D");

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

