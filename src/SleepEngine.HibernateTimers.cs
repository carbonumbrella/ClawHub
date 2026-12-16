using System;

namespace ClawHub
{
    static partial class SleepEngine
    {
        internal sealed record HibernateTimers(string Scheme, int DisplayAc, int DisplayBattery,
            int SleepAc, int SleepBattery, bool HibernationEnabled)
        {
            internal int DisplayTimeout(bool battery) => battery ? DisplayBattery : DisplayAc;
            internal bool CanHibernateWhileIdle(bool battery) =>
                HibernationEnabled && (battery ? SleepBattery : SleepAc) == 0;
        }

        internal static HibernateTimers ReadHibernateTimers()
        {
            string scheme = ActiveScheme();
            string sleep = RunPowerCfg($"/query {scheme} {SubSleep} {GuidStandbyIdle}");
            string video = RunPowerCfg($"/query {scheme} {SubVideo} {GuidVideoIdle}");
            if (!TryReadAcDc(sleep, GuidStandbyIdle, out int sleepAc, out int sleepBattery) ||
                !TryReadAcDc(video, GuidVideoIdle, out int displayAc, out int displayBattery) ||
                ActiveScheme() != scheme || sleepAc < 0 || sleepBattery < 0 || displayAc < 0 || displayBattery < 0)
                throw new InvalidOperationException(Lang.S("HibernateTimersReadFailed"));
            return new(scheme, displayAc, displayBattery, sleepAc, sleepBattery, IsHibernateEnabled());
        }

        internal static void SetDisplayIdleTimeout(HibernateTimers expected, bool battery, int seconds)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(seconds);
            var current = ReadHibernateTimers();
            if (current.Scheme != expected.Scheme || current.DisplayTimeout(battery) != expected.DisplayTimeout(battery))
                throw new InvalidOperationException(Lang.S("HibernateTimersChanged"));
            int previous = current.DisplayTimeout(battery);
            if (previous == seconds) return;
            string source = battery ? "/setdcvalueindex" : "/setacvalueindex";
            string command = $"{source} {current.Scheme} {SubVideo} {GuidVideoIdle}";
            bool wrote = false;
            try
            {
                RunPowerCfg($"{command} {seconds}");
                wrote = true;
                if (ActiveScheme() != current.Scheme) throw new InvalidOperationException(Lang.S("HibernateTimersChanged"));
                RunPowerCfg($"/setactive {current.Scheme}");
                var verified = ReadHibernateTimers();
                if (verified.Scheme != current.Scheme || verified.DisplayTimeout(battery) != seconds)
                    throw new InvalidOperationException(Lang.S("HibernateTimersWriteFailed"));
            }
            catch
            {
                if (wrote)
                {
                    try
                    {
                        string video = RunPowerCfg($"/query {current.Scheme} {SubVideo} {GuidVideoIdle}");
                        if (TryReadAcDc(video, GuidVideoIdle, out int ac, out int dc) && (battery ? dc : ac) == seconds)
                        {
                            RunPowerCfg($"{command} {previous}");
                            if (ActiveScheme() == current.Scheme) RunPowerCfg($"/setactive {current.Scheme}");
                            video = RunPowerCfg($"/query {current.Scheme} {SubVideo} {GuidVideoIdle}");
                            if (!TryReadAcDc(video, GuidVideoIdle, out ac, out dc) || (battery ? dc : ac) != previous)
                                throw new InvalidOperationException();
                        }
                    }
                    catch { throw new InvalidOperationException(Lang.S("HibernateTimersRollbackFailed")); }
                }
                throw;
            }
        }
    }
}
