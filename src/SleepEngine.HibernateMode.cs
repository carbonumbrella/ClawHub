using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32;

namespace ClawHub
{
    internal enum HibernateModeState { Off, ConfiguredInWindows, Active, OtherScheme, Changed, Unavailable }

    static partial class SleepEngine
    {
        private const string HibernateModeApply = "--apply-hibernate-mode";
        private const string HibernateModeRestore = "--restore-hibernate-mode";
        private const string ShowSleepOption = "ShowSleepOption";
        private const string HibernatePowerKey = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power";
        private const string GuidSleepButton = "96996bc0-ad50-47ec-923b-6f41874dd9eb";
        private static readonly string HibernateModeBackupPath = Path.Combine(HubSettings.Dir, "hibernate-mode-backup.json");

        private enum HiberFile { Off, Reduced, Full }
        private sealed record SchemeValues(int SleepAC, int SleepDC, int ButtonAC, int ButtonDC,
            int SleepButtonAC, int SleepButtonDC);
        private sealed record HibernateModeBackup(string Scheme, SchemeValues Before, HiberFile File,
            int? HibernateMenu, int? SleepMenu, bool HideSleep);

        internal static bool HasHibernateModeBackup => File.Exists(HibernateModeBackupPath);

        internal static HibernateModeState ReadHibernateModeState()
        {
            bool managed = HasHibernateModeBackup;
            try
            {
                string scheme = ActiveScheme();
                if (!managed)
                    return IsNativeHibernateConfigured(ReadHibernateModeScheme(scheme))
                        ? HibernateModeState.ConfiguredInWindows : HibernateModeState.Off;
                var backup = ReadHibernateModeBackup();
                if (scheme != backup.Scheme) return HibernateModeState.OtherScheme;
                return IsHibernateModeApplied(backup) ? HibernateModeState.Active : HibernateModeState.Changed;
            }
            catch { return managed ? HibernateModeState.Changed : HibernateModeState.Unavailable; }
        }

        internal static bool IsHibernateModeCommand(string command) =>
            command is HibernateModeApply or HibernateModeRestore or WindowsPowerDefaultsCommand;

        internal static (bool Ok, string? Error) ChangeHibernateModeElevated(bool restore) =>
            RunPowerModeElevated(restore ? HibernateModeRestore : HibernateModeApply, "HibernateModeFailed");

        private static (bool Ok, string? Error) RunPowerModeElevated(string command, string failedKey)
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, command)
                {
                    UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
                });
                if (process == null) return (false, Lang.S("UacFail"));
                if (!process.WaitForExit(120000)) return (false, Lang.S("TimeoutErr"));
                return process.ExitCode switch
                {
                    0 => (true, null),
                    2 => (false, Lang.S("HibernateMenuBlocked")),
                    3 => (false, Lang.S("HibernateModeRecoveryNeeded")),
                    4 => (false, Lang.S("RestoreWindowsPowerRollbackFailed")),
                    _ => (false, Lang.S(failedKey))
                };
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return (false, Lang.S("UacFail")); }
            catch (Exception ex) { return (false, ex.Message); }
        }

        internal static int RunHibernateModeCommand(string command)
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 1;
            using var mutex = new Mutex(false, @"Global\ClawHub.HibernateMode");
            bool owns;
            try { owns = mutex.WaitOne(3000); }
            catch (AbandonedMutexException) { owns = true; }
            if (!owns) return 1;
            try
            {
                if (command == WindowsPowerDefaultsCommand) return RunWindowsPowerDefaults();
                if (command == HibernateModeRestore)
                {
                    if (!HasHibernateModeBackup) return 0;
                    RestoreHibernateMode(ReadHibernateModeBackup());
                    File.Delete(HibernateModeBackupPath);
                    return 0;
                }
                if (HasHibernateModeBackup) return 3;
                if (GetHibernateMenuState() == HibernateMenuState.Blocked) return 2;
                string scheme = ActiveScheme();
                var current = ReadHibernateModeScheme(scheme);
                if (IsNativeHibernateConfigured(current)) return 0;
                var backup = new HibernateModeBackup(scheme, current, ReadHiberFile(),
                    ReadMenuPreference(ShowHibernateOption), ReadMenuPreference(ShowSleepOption),
                    Registry.GetValue(ExplorerPolicyKey, ShowSleepOption, null) == null);
                WriteHibernateModeBackup(backup);
                try
                {
                    if (ActiveScheme() != scheme) throw new InvalidOperationException("The active power scheme changed.");
                    ApplyHibernateMode(backup);
                    if (ActiveScheme() != scheme || !IsHibernateModeApplied(backup))
                        throw new InvalidOperationException("Could not verify the hibernation mode.");
                    return 0;
                }
                catch (Exception ex)
                {
                    Trace.WriteLine(ex);
                    RestoreHibernateMode(backup);
                    File.Delete(HibernateModeBackupPath);
                    return 1;
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine(ex);
                return HasHibernateModeBackup ? 3 : 1;
            }
            finally { mutex.ReleaseMutex(); }
        }

        private static void ApplyHibernateMode(HibernateModeBackup backup)
        {
            if (backup.File != HiberFile.Full)
            {
                if (RunHibernateSetup(menuOnly: false) != 0)
                    throw new InvalidOperationException("Could not enable full hibernation.");
            }
            ChangeHibernateModeScheme(backup, restore: false);
            if (RunHibernateSetup(menuOnly: true) != 0)
                throw new InvalidOperationException("Could not show Hibernate in the Windows power menu.");
            if (backup.HideSleep && backup.SleepMenu != 0)
                WriteMenuPreference(ShowSleepOption, 0);
        }

        private static void RestoreHibernateMode(HibernateModeBackup backup)
        {
            // Keep the snapshot if a write fails so the user can retry. Changes made elsewhere
            // after applying the mode are preserved if they no longer match this mode's values.
            ChangeHibernateModeScheme(backup, restore: true);
            if (backup.HideSleep && backup.SleepMenu != 0 && ReadMenuPreference(ShowSleepOption) == 0)
                RestoreMenuPreference(ShowSleepOption, backup.SleepMenu);
            if (backup.HibernateMenu != 1 && ReadMenuPreference(ShowHibernateOption) == 1)
                RestoreMenuPreference(ShowHibernateOption, backup.HibernateMenu);
            if (backup.File == HiberFile.Off && ReadHiberFile() != HiberFile.Off)
            {
                RunPowerCfg("/hibernate off");
                if (ReadHiberFile() != HiberFile.Off) throw new InvalidOperationException("Could not restore disabled hibernation.");
            }
            else if (backup.File == HiberFile.Reduced && ReadHiberFile() == HiberFile.Full)
            {
                RunPowerCfg("/hibernate /type reduced");
                if (ReadHiberFile() != HiberFile.Reduced) throw new InvalidOperationException("Could not restore the reduced hibernation file.");
            }
        }

        private static void RestoreMenuPreference(string name, int? value)
        {
            WriteMenuPreference(name, value);
            if (ReadMenuPreference(name) != value) throw new InvalidOperationException("Could not restore Windows power menu settings.");
        }

        private static SchemeValues ReadHibernateModeScheme(string scheme)
        {
            string sleep = RunPowerCfg($"/qh {scheme} {SubSleep}");
            string buttons = RunPowerCfg($"/qh {scheme} {SubButtons}");
            if (!TryReadAcDc(sleep, GuidStandbyIdle, out int acIdle, out int dcIdle) ||
                !TryReadAcDc(buttons, GuidPowerButton, out int acButton, out int dcButton) ||
                !TryReadAcDc(buttons, GuidSleepButton, out int acSleepButton, out int dcSleepButton))
                throw new InvalidOperationException("Could not read sleep timers and button policies.");
            return new(acIdle, dcIdle, acButton, dcButton, acSleepButton, dcSleepButton);
        }

        private static bool ShouldWriteHibernateSetting(int current, int before, int desired, bool restore) =>
            restore ? before != desired && current == desired : current != desired;

        private static void ChangeHibernateModeScheme(HibernateModeBackup backup, bool restore)
        {
            string scheme = backup.Scheme;
            var current = ReadHibernateModeScheme(scheme);
            var previous = backup.Before;
            bool changed = false;
            int Set(bool battery, string group, string setting, int before, int actual, int desired)
            {
                if (!ShouldWriteHibernateSetting(actual, before, desired, restore)) return actual;
                string action = battery ? "/setdcvalueindex" : "/setacvalueindex";
                int value = restore ? before : desired;
                RunPowerCfg($"{action} {scheme} {group} {setting} {value}");
                changed = true;
                return value;
            }
            var expected = new SchemeValues(
                Set(false, SubSleep, GuidStandbyIdle, previous.SleepAC, current.SleepAC, 0),
                Set(true, SubSleep, GuidStandbyIdle, previous.SleepDC, current.SleepDC, 0),
                Set(false, SubButtons, GuidPowerButton, previous.ButtonAC, current.ButtonAC, 2),
                Set(true, SubButtons, GuidPowerButton, previous.ButtonDC, current.ButtonDC, 2),
                Set(false, SubButtons, GuidSleepButton, previous.SleepButtonAC, current.SleepButtonAC, 2),
                Set(true, SubButtons, GuidSleepButton, previous.SleepButtonDC, current.SleepButtonDC, 2));
            if ((changed || restore) && ActiveScheme() == scheme) RunPowerCfg($"/setactive {scheme}");
            if (ReadHibernateModeScheme(scheme) != expected)
                throw new InvalidOperationException("Windows did not retain the expected timer and button values.");
        }

        private static bool IsHibernateModeApplied(HibernateModeBackup backup) =>
            ReadHibernateModeScheme(backup.Scheme) == new SchemeValues(0, 0, 2, 2, 2, 2) &&
            IsHibernateEnabled() && GetHibernateMenuState() == HibernateMenuState.Shown &&
            (!backup.HideSleep || ReadMenuPreference(ShowSleepOption) == 0);

        private static bool IsNativeHibernateConfigured(SchemeValues values) =>
            values is { SleepAC: 0, SleepDC: 0, ButtonAC: 2, ButtonDC: 2 } &&
            IsHibernateEnabled() && GetHibernateMenuState() == HibernateMenuState.Shown;

        private static HiberFile ReadHiberFile() => Registry.GetValue(HibernatePowerKey, "HibernateEnabled", null) is not 1
            ? HiberFile.Off
            : Registry.GetValue(HibernatePowerKey, "HiberFileType", null) is 1 ? HiberFile.Reduced : HiberFile.Full;

        private static int? ReadMenuPreference(string name) => Registry.GetValue(HibernateMenuKey, name, null) as int?;

        private static void WriteMenuPreference(string name, int? value)
        {
            using var key = Registry.LocalMachine.CreateSubKey(HibernateMenuKey[(HibernateMenuKey.IndexOf('\\') + 1)..])
                ?? throw new InvalidOperationException("Could not open Windows power menu settings.");
            if (value.HasValue) key.SetValue(name, value.Value, RegistryValueKind.DWord);
            else key.DeleteValue(name, throwOnMissingValue: false);
        }

        private static void WriteHibernateModeBackup(HibernateModeBackup backup)
        {
            Directory.CreateDirectory(HubSettings.Dir);
            string temporary = HibernateModeBackupPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(backup));
                File.Move(temporary, HibernateModeBackupPath);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private static HibernateModeBackup ReadHibernateModeBackup()
        {
            var backup = JsonSerializer.Deserialize<HibernateModeBackup>(File.ReadAllText(HibernateModeBackupPath));
            if (backup == null || backup.Before == null || !Guid.TryParseExact(backup.Scheme, "D", out _) ||
                !Enum.IsDefined(backup.File) || backup.Before.SleepAC < 0 || backup.Before.SleepDC < 0 ||
                backup.Before.ButtonAC is < 0 or > 4 || backup.Before.ButtonDC is < 0 or > 4 ||
                backup.Before.SleepButtonAC is < 0 or > 4 || backup.Before.SleepButtonDC is < 0 or > 4)
                throw new InvalidDataException("Invalid hibernation-mode backup.");
            return backup;
        }
    }
}
