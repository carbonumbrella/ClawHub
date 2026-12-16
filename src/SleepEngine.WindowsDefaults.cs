using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace ClawHub
{
    static partial class SleepEngine
    {
        private const string WindowsPowerDefaultsCommand = "--restore-windows-power-defaults";
        private const string SubPresence = "8619b916-e004-4dd8-9b66-dae86f806698";
        private const string GuidStandbyBudget = "9fe527be-1b70-48da-930d-7bcf17b44990";
        private const string GuidStandbyBudgetInterval = "61f45dfe-1919-4180-bb46-8cc70e0b38f1";

        private sealed record DefaultChange(WindowsPowerScheme.Setting Setting, uint Before, uint Default);

        internal static (bool Ok, string? Error) RestoreWindowsPowerElevated() =>
            RunPowerModeElevated(WindowsPowerDefaultsCommand, "RestoreWindowsPowerFailed");

        private static IReadOnlyList<DefaultChange> ReadWindowsPowerDefaults(Guid scheme)
        {
            Guid personality = WindowsPowerScheme.Personality(scheme);
            var changes = new List<DefaultChange>();
            void Add(bool battery, string group, string index, bool optional)
            {
                var setting = new WindowsPowerScheme.Setting(Guid.Parse(group), Guid.Parse(index), battery, optional);
                if (WindowsPowerScheme.Read(scheme, setting) is uint before &&
                    WindowsPowerScheme.ReadDefault(personality, setting) is uint wanted)
                    changes.Add(new(setting, before, wanted));
            }
            foreach (bool battery in new[] { false, true })
            {
                Add(battery, SubVideo, GuidVideoIdle, false);
                Add(battery, SubSleep, GuidStandbyIdle, false);
                Add(battery, SubSleep, GuidHibernateIdle, false);
                Add(battery, SubButtons, GuidPowerButton, false);
                Add(battery, SubButtons, GuidSleepButton, false);
                Add(battery, SubSleep, GuidRtcWake, true);
                Add(battery, SubSleep, GuidHybridSleep, true);
                Add(battery, SubNone, GuidConnectivity, true);
            }
            Add(true, SubPresence, GuidStandbyBudget, true);
            Add(true, SubPresence, GuidStandbyBudgetInterval, true);
            return changes;
        }

        private static int RunWindowsPowerDefaults()
        {
            Guid scheme = WindowsPowerScheme.Active();
            var defaults = ReadWindowsPowerDefaults(scheme);
            var written = new Stack<DefaultChange>();
            HibernateModeBackup? backup = null;
            if (HasHibernateModeBackup)
            {
                var candidate = ReadHibernateModeBackup();
                if (Guid.Parse(candidate.Scheme) == scheme) backup = candidate;
            }
            int? oldHibernateMenu = ReadMenuPreference(ShowHibernateOption);
            int? oldSleepMenu = ReadMenuPreference(ShowSleepOption);
            bool restoredHibernateMenu = false, restoredSleepMenu = false;
            try
            {
                if (WindowsPowerScheme.Active() != scheme) throw new InvalidOperationException();
                foreach (var change in defaults)
                {
                    if (change.Before == change.Default) continue;
                    if (WindowsPowerScheme.Read(scheme, change.Setting) != change.Before)
                        throw new InvalidOperationException("A Windows power value changed during reset.");
                    WindowsPowerScheme.Write(scheme, change.Setting, change.Default);
                    written.Push(change);
                }
                if (written.Count > 0) WindowsPowerScheme.Reapply(scheme);
                foreach (var change in defaults)
                    if (WindowsPowerScheme.Read(scheme, change.Setting) != change.Default)
                        throw new InvalidOperationException("Windows did not retain a default value.");
                if (WindowsPowerScheme.Active() != scheme) throw new InvalidOperationException();

                // Remove only power-menu preferences owned by the mode. Leave the global hiberfile alone.
                if (backup != null)
                {
                    if (backup.HideSleep && backup.SleepMenu != 0 && oldSleepMenu == 0)
                    {
                        restoredSleepMenu = true;
                        RestoreMenuPreference(ShowSleepOption, backup.SleepMenu);
                    }
                    if (backup.HibernateMenu != 1 && oldHibernateMenu == 1)
                    {
                        restoredHibernateMenu = true;
                        RestoreMenuPreference(ShowHibernateOption, backup.HibernateMenu);
                    }
                    File.Delete(HibernateModeBackupPath);
                }
                return 0;
            }
            catch (Exception ex)
            {
                Trace.WriteLine(ex);
                bool rollbackOk = true;
                foreach (var change in written)
                {
                    try
                    {
                        if (WindowsPowerScheme.Read(scheme, change.Setting) != change.Default) continue;
                        WindowsPowerScheme.Write(scheme, change.Setting, change.Before);
                        rollbackOk &= WindowsPowerScheme.Read(scheme, change.Setting) == change.Before;
                    }
                    catch { rollbackOk = false; }
                }
                try
                {
                    if (written.Count > 0 && WindowsPowerScheme.Active() == scheme) WindowsPowerScheme.Reapply(scheme);
                    if (restoredSleepMenu) RestoreMenuPreference(ShowSleepOption, oldSleepMenu);
                    if (restoredHibernateMenu) RestoreMenuPreference(ShowHibernateOption, oldHibernateMenu);
                }
                catch { rollbackOk = false; }
                return rollbackOk ? 1 : 4;
            }
        }
    }
}
