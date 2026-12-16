using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ClawHub
{
    public partial class MainWindow
    {
        private SleepEngine.HibernateTimers? _hibernateTimers;
        private bool TimerUsesBattery => TimerBattery.IsChecked == true;

        private int SavedIdleDelay(bool battery) => battery
            ? Cfg.IdleHibernateBatterySeconds : Cfg.IdleHibernateAcSeconds;

        private async Task RefreshHibernateTimersAsync()
        {
            try { _hibernateTimers = await Task.Run(SleepEngine.ReadHibernateTimers); }
            catch { _hibernateTimers = null; }
            UpdateHibernateTimerControls();
        }

        private void HibernateTimerSource_Changed(object sender, RoutedEventArgs e)
        {
            if (!_loading && DisplayIdleOptions != null) UpdateHibernateTimerControls();
        }

        private async void HibernateTimerValue_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy || _loading || _renderOnly || _hibernateTimers is not { } expected ||
                sender is not RadioButton option ||
                !int.TryParse(option.Tag?.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out int seconds))
                return;

            bool battery = TimerUsesBattery;
            bool display = option.GroupName == "displayIdle";
            int previous = display ? expected.DisplayTimeout(battery) : SavedIdleDelay(battery);
            if (seconds == previous) return;
            await RunBusyAsync(async () =>
            {
                try
                {
                    if (display)
                        await Task.Run(() => SleepEngine.SetDisplayIdleTimeout(expected, battery, seconds));
                    else
                        await SaveIdleHibernateDelayAsync(expected.Scheme, battery, previous, seconds);
                }
                finally { await RefreshHibernateTimersAsync(); }
            });
        }

        private void UpdateHibernateTimerControls()
        {
            bool available = _hibernateTimers != null;
            DisplayIdleOptions.IsEnabled = DirectHibernateOptions.IsEnabled = available;
            TxtDisplayIdleCustom.Visibility = Visibility.Collapsed;
            if (_hibernateTimers is not { } settings)
            {
                TxtHibernateTimerNote.Text = Lang.S("HibernateTimersReadFailed");
                return;
            }
            bool battery = TimerUsesBattery;
            bool canHibernate = settings.CanHibernateWhileIdle(battery);
            int display = settings.DisplayTimeout(battery);
            bool known = SelectTimerOption(DisplayIdleOptions, display);
            SelectTimerOption(DirectHibernateOptions, SavedIdleDelay(battery), canHibernate);
            if (!known)
            {
                TxtDisplayIdleCustom.Text = Lang.F("HibernateTimerCurrentValue", TimerDuration(display));
                TxtDisplayIdleCustom.Visibility = Visibility.Visible;
            }
            TxtHibernateTimerNote.Text = Lang.S(canHibernate ? "DirectHibernateTimerHint" : "DirectHibernateTimerBlocked");
        }

        private static bool SelectTimerOption(Panel options, int seconds, bool allowNonzero = true)
        {
            bool selected = false;
            string expected = seconds.ToString(CultureInfo.InvariantCulture);
            foreach (UIElement item in options.Children)
            {
                if (item is not RadioButton option) continue;
                bool match = option.Tag?.ToString() == expected;
                option.IsEnabled = allowNonzero || option.Tag?.ToString() == "0";
                option.IsChecked = match;
                selected |= match;
            }
            return selected;
        }

        private static string TimerDuration(int seconds) => seconds == 0 ? Lang.S("Off") : FormatDuration(seconds);

        private async Task SaveIdleHibernateDelayAsync(string scheme, bool battery, int previous, int seconds)
        {
            var live = await Task.Run(SleepEngine.ReadHibernateTimers);
            if (live.Scheme != scheme || SavedIdleDelay(battery) != previous)
                throw new InvalidOperationException(Lang.S("HibernateTimersChanged"));
            if (seconds != 0 && !live.CanHibernateWhileIdle(battery))
                throw new InvalidOperationException(Lang.S("DirectHibernateTimerBlocked"));

            SetIdleDelay(battery, seconds);
            try { Cfg.Save(); }
            catch
            {
                SetIdleDelay(battery, previous);
                throw;
            }
            AppRef.UpdateIdleHibernation();
        }

        private void SetIdleDelay(bool battery, int seconds)
        {
            if (battery) Cfg.IdleHibernateBatterySeconds = IdleHibernation.ValidDelay(seconds);
            else Cfg.IdleHibernateAcSeconds = IdleHibernation.ValidDelay(seconds);
        }
    }
}
