using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ClawHub
{
    public sealed class LegacyAppInfo
    {
        public string Name { get; init; } = "";
        public bool ProcessRunning { get; init; }
        public bool TaskExists { get; init; }
        public bool Installed { get; init; }
    }

    public static class MigrationEngine
    {
        private static readonly (string Name, string Proc, string Task, string[] Paths, string[] UninstallIds)[] Apps =
        [
            ("ArcSyncSwitch", "ArcSyncSwitch", "ArcSyncSwitch",
                [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ArcSyncSwitch")],
                ["{8F4C2A19-7B3E-4D12-9A5E-3C6F8E2D4B01}_is1"]),
            ("ClawAmbilight", "ClawAmbilight", "ClawAmbilight",
                [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ClawAmbilight")],
                ["{6C1B7E2A-4F3D-4C8E-9B5A-2E7D1C0A9F31}_is1"]),
            ("kbdhaptic", "kbdhaptic", "kbdhaptic",
                [
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "kbdhaptic"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "kbdhaptic")
                ],
                []),
            ("ClawSleep", "ClawSleep", "ClawSleep",
                [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ClawSleep")],
                ["{4C7A91E2-8B35-4D6F-A21C-9E5F7B1D3A08}_is1"])
        ];

        public static List<LegacyAppInfo> Scan()
        {
            var list = new List<LegacyAppInfo>();
            foreach (var (name, proc, task, paths, uninstIds) in Apps)
            {
                bool running = Process.GetProcessesByName(proc).Length > 0;
                bool hasTask = Schtasks($"/Query /TN \"{task}\"") == 0;
                bool inst = paths.Any(Directory.Exists) || uninstIds.Any(UninstallKeyExists);
                if (running || hasTask || inst)
                    list.Add(new LegacyAppInfo { Name = name, ProcessRunning = running, TaskExists = hasTask, Installed = inst });
            }
            return list;
        }

        private static bool UninstallKeyExists(string keyName)
        {
            try
            {
                using var hkcu = Microsoft.Win32.Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{keyName}");
                if (hkcu != null) return true;
                using var hklm = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{keyName}");
                return hklm != null;
            }
            catch { return false; }
        }

        public static int StopAndDisableTasks()
        {
            int count = 0;
            foreach (var (_, proc, task, _, _) in Apps)
            {
                foreach (var p in Process.GetProcessesByName(proc))
                {
                    try
                    {
                        if (proc is "ClawAmbilight" or "ArcSyncSwitch" or "ClawSleep" && p.MainModule?.FileName is string exe)
                            Process.Start(new ProcessStartInfo(exe, "--quit") { UseShellExecute = false, CreateNoWindow = true })?.WaitForExit(1500);
                        if (!p.HasExited) p.Kill();
                        count++;
                    }
                    catch { }
                }
                if (Schtasks($"/Query /TN \"{task}\"") == 0)
                {
                    Schtasks($"/Change /TN \"{task}\" /DISABLE");
                    count++;
                }
            }
            return count;
        }

        private static int Schtasks(string args)
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo("schtasks.exe", args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                })!;
                p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                p.WaitForExit(5000);
                return p.ExitCode;
            }
            catch { return -1; }
        }
    }
}
