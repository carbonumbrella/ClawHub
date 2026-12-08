using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ClawHub
{
    public partial class MainWindow : Window
    {
        private readonly bool _renderOnly;
        private readonly DispatcherTimer _ambTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
        private readonly Border[] _ledDots = new Border[9];
        private readonly SolidColorBrush[] _ledBrushes = new SolidColorBrush[9];
        private bool _loading = true;
        private AppConfig _sleepCfg = new();
        private SleepSettings _sleepLive = SleepEngine.Preset(SleepProfile.Portable);
        private List<WakeSourceItem> _wakeItems = new();

        public int TabCount => 4;

        public MainWindow() : this(false) { }

        public MainWindow(bool renderOnly)
        {
            _renderOnly = renderOnly;
            InitializeComponent();
            var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            if (ver != null) TxtVersion.Text = $"v{ver.ToString(3)}";
            BuildLedPreview();
            PickLeftCtrl.ColorChanged += hex => { if (_loading || _renderOnly) return; Cfg.Ambilight.StaticLeft = hex; ApplyAmbilightLive(save: false); };
            PickLeftCtrl.ColorCommitted += hex => { if (_loading || _renderOnly) return; Cfg.Ambilight.StaticLeft = hex; ApplyAmbilightLive(save: true); };
            PickRightCtrl.ColorChanged += hex => { if (_loading || _renderOnly) return; if (Cfg.Ambilight.Mode == LightMode.Buttons) Cfg.Ambilight.ButtonsColor = hex; else Cfg.Ambilight.StaticRight = hex; ApplyAmbilightLive(save: false); };
            PickRightCtrl.ColorCommitted += hex => { if (_loading || _renderOnly) return; if (Cfg.Ambilight.Mode == LightMode.Buttons) Cfg.Ambilight.ButtonsColor = hex; else Cfg.Ambilight.StaticRight = hex; ApplyAmbilightLive(save: true); };
            Closing += (_, e) => { if (!_renderOnly) ((App)Application.Current).HandleWindowClosing(e); };

            if (!_renderOnly)
            {
                _ambTimer.Tick += (_, _) => UpdateAmbilightPreview();
                IsVisibleChanged += (_, _) =>
                {
                    if (IsVisible) { UpdateAmbilightPreview(); _ambTimer.Start(); }
                    else _ambTimer.Stop();
                };
            }

            LoadFromConfig();
            RefreshAllTexts();
            if (!_renderOnly)
            {
                RefreshDisplayStatus();
                RefreshSleepStatus();
            }
        }

        private App AppRef => (App)Application.Current;
        private HubSettings Cfg => _renderOnly ? new HubSettings() : AppRef.Config;

        private void BuildLedPreview()
        {
            LedPreviewGrid.Children.Clear();
            for (int i = 0; i < 9; i++)
            {
                var brush = new SolidColorBrush(Color.FromRgb(40, 40, 48));
                _ledBrushes[i] = brush;
                var b = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Margin = new Thickness(2, 0, 2, 0),
                    Background = brush
                };
                _ledDots[i] = b;
                LedPreviewGrid.Children.Add(b);
            }
        }

        private void LoadFromConfig()
        {
            _loading = true;
            try
            {
                var c = Cfg;
                ChkVrrCheckLogon.IsChecked = c.VrrCheckOnLogon;
                ChkSleepCheckLogon.IsChecked = c.SleepCheckOnLogon;
                ChkAutoRotate.IsChecked = c.AutoRotateEnabled;
                ChkHaptics.IsChecked = c.HapticsEnabled;
                PnlHapticStrength.IsEnabled = c.HapticsEnabled;
                ChkExplorerNav.IsChecked = c.ExplorerNavEnabled;
                ChkDesktopNav.IsChecked = c.DesktopNavEnabled;
                (c.HapticStrength == 0 ? HapSoft : c.HapticStrength == 2 ? HapStrong : HapMed).IsChecked = true;
                ChkMinToTray.IsChecked = c.MinimizeToTray;
                ChkAutostart.IsChecked = c.Autostart || (!_renderOnly && LogonTask.Exists());

                var a = c.Ambilight;
                ChkAmbilightOn.IsChecked = a.Enabled;
                (a.Mode switch
                {
                    LightMode.Vibrant => AmbVibrant,
                    LightMode.Static => AmbStatic,
                    LightMode.Buttons => AmbButtons,
                    _ => AmbAmbient
                }).IsChecked = true;
                (a.Fps <= 20 ? AmbFps15 : a.Fps >= 50 ? AmbFps60 : AmbFps30).IsChecked = true;
                (a.BrightnessSource == BrightnessSource.Manual ? AmbBrightManual : AmbBrightFollow).IsChecked = true;
                SldAmbBright.Value = a.Brightness;
                TxtAmbBrightVal.Text = $"{a.Brightness}%";
                SldAmbSat.Value = a.Saturation;
                TxtAmbSatVal.Text = $"{a.Saturation:F1}x";
                SldAmbSmooth.Value = a.Smoothness;
                TxtAmbSmoothVal.Text = $"{a.Smoothness:F2}";
                (a.OnBattery switch
                {
                    BatteryPolicy.Normal => AmbBatNormal,
                    BatteryPolicy.Off => AmbBatOff,
                    _ => AmbBatEco
                }).IsChecked = true;
                UpdateAmbilightColorButtons();
            }
            finally { _loading = false; }
        }

        public void ReloadFromExternalConfig() => LoadFromConfig();

        public void RefreshAllTexts()
        {
            BtnLang.Content = Lang.Preference switch
            {
                "ru" => Lang.S("LangBtnRu"),
                "en" => Lang.S("LangBtnEn"),
                _ => Lang.S("LangBtnAuto")
            };
            UpdateAmbilightColorButtons();
            if (!_renderOnly)
            {
                RefreshRotateStatus();
                RefreshDisplayStatus();
                RefreshSleepStatus();
            }
        }

        // ---- Header & Navigation ----
        private void TitleBar_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ChangedButton == System.Windows.Input.MouseButton.Left) DragMove();
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

        private void BtnTheme_Click(object sender, RoutedEventArgs e)
        {
            if (_renderOnly) return;
            Cfg.ThemeMode = Cfg.ThemeMode switch
            {
                ThemePreference.Auto => ThemePreference.Dark,
                ThemePreference.Dark => ThemePreference.Light,
                _ => ThemePreference.Auto
            };
            Cfg.Save();
            AppRef.ApplyTheme(Cfg.ThemeMode);
        }

        private void BtnLang_Click(object sender, RoutedEventArgs e)
        {
            if (_renderOnly) return;
            Cfg.Language = Cfg.Language switch
            {
                "auto" => "ru",
                "ru" => "en",
                _ => "auto"
            };
            Cfg.Save();
            AppRef.RefreshLanguage();
        }

        private void NavTab_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton rb && int.TryParse(rb.Tag?.ToString(), out int idx))
                SelectTab(idx);
        }

        public void SelectTab(int index)
        {
            if (Panel0 == null) return;
            Panel0.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            Panel1.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
            Panel2.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
            Panel3.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
            RadioButton[] tabs = [NavTab0, NavTab1, NavTab2, NavTab3];
            if (index >= 0 && index < tabs.Length && tabs[index] != null) tabs[index].IsChecked = true;
        }

        // ---- TAB 0: Display & VRR ----
        private void RefreshDisplayStatus()
        {
            _loading = true;
            try
            {
                var snap = ArcSyncEngine.Query();
                uint hz = DisplayEngine.GetCurrentRefreshHz();
                string lfcStr = snap.LfcEnabled ? "On" : "Off";
                if (!snap.ControlLibOk)
                {
                    TxtVrrStatus.Text = string.IsNullOrEmpty(snap.Error)
                        ? Lang.S("ErrNoArcDisplay")
                        : $"{snap.Error} (LFC: {lfcStr})";
                }
                else
                {
                    string modeStr = snap.DetectedMode switch
                    {
                        VrrMode.Full => Lang.S("VrrFull"),
                        VrrMode.Stock => Lang.S("VrrStock"),
                        VrrMode.Off => (hz > 0 && hz <= 60) ? Lang.S("VrrOff60") : Lang.S("VrrOff"),
                        _ => "?"
                    };
                    TxtVrrStatus.Text = Lang.IsRu
                        ? $"Режим: {modeStr} | LFC: {lfcStr} | Диапазон: {snap.ActiveMinHz:F0}..{snap.ActiveMaxHz:F0} Гц"
                        : $"Mode: {modeStr} | LFC: {lfcStr} | Range: {snap.ActiveMinHz:F0}..{snap.ActiveMaxHz:F0} Hz";
                }
                bool want60 = Cfg.VrrExpectedMode == "off60";
                var fallback = Cfg.VrrExpectedMode switch { "stock" => VrrMode.Stock, "off" or "off60" => VrrMode.Off, _ => VrrMode.Full };
                var shownMode = snap.DetectedMode ?? fallback;
                bool is60 = shownMode == VrrMode.Off && (snap.ControlLibOk ? (hz > 0 && hz <= 60) : want60);
                Vrr48.IsChecked = shownMode == VrrMode.Full;
                Vrr60.IsChecked = shownMode == VrrMode.Stock;
                VrrOff.IsChecked = shownMode == VrrMode.Off && !is60;
                VrrOff60.IsChecked = is60;
                ChkLfc.IsChecked = snap.D3dOk ? snap.LfcEnabled : Cfg.VrrExpectedLfc;

                Vrr48.IsEnabled = snap.ControlLibOk;
                Vrr60.IsEnabled = snap.ControlLibOk;
                VrrOff.IsEnabled = snap.ControlLibOk;
                VrrOff60.IsEnabled = snap.ControlLibOk;
                ChkLfc.IsEnabled = snap.ControlLibOk && snap.D3dOk && shownMode != VrrMode.Off;
            }
            catch (Exception ex)
            {
                TxtVrrStatus.Text = ex.Message;
            }
            finally { _loading = false; }

            bool resInst = DisplayEngine.IsCustomResolutionInstalled();
            TxtResStatus.Text = resInst
                ? (Lang.IsRu ? "1600x1000 и 1536x960: установлены" : "1600x1000 & 1536x960: installed")
                : (Lang.IsRu ? "1600x1000 и 1536x960: не установлены" : "1600x1000 & 1536x960: not installed");
            BtnResInstall.IsEnabled = !resInst;
            BtnResRemove.IsEnabled = resInst;

            bool colInst = DisplayEngine.IsColorProfileInstalled();
            BtnColorApply.IsEnabled = !colInst;
            BtnColorRemove.IsEnabled = colInst;
            RefreshRotateStatus();
        }

        private void RefreshRotateStatus()
        {
            bool prov = InputEngine.IsAutoRotateProvisioned();
            bool unl = InputEngine.IsRotationUnlocked();
            TxtRotateStatus.Text = !prov
                ? (Lang.IsRu ? "Датчик поворота не включён в системе" : "Orientation sensor is not enabled in Windows")
                : unl
                    ? (Lang.IsRu ? "Поворот активен (системный замок снят)" : "Active (Windows rotation lock is off)")
                    : (Lang.IsRu ? "Заблокировано в быстрых настройках Windows" : "Locked in Windows Quick Settings");
        }

        private void VrrOption_Click(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly) return;
            bool off60 = VrrOff60.IsChecked == true;
            VrrMode mode = Vrr48.IsChecked == true ? VrrMode.Full
                : Vrr60.IsChecked == true ? VrrMode.Stock
                : VrrMode.Off;
            bool lfc = ChkLfc.IsChecked == true;

            var prevSnap = ArcSyncEngine.Query();
            var (ok, msg, _) = ArcSyncEngine.Apply(mode, lfc);
            if (!ok)
            {
                if (!string.IsNullOrEmpty(msg)) ShowResult((false, msg));
                RefreshDisplayStatus();
                return;
            }

            uint targetHz = off60 ? 60u : 120u;
            uint curHz = DisplayEngine.GetCurrentRefreshHz();
            if (curHz != targetHz && !DisplayEngine.SetRefreshHz(targetHz))
            {
                if (prevSnap.ControlLibOk && prevSnap.DetectedMode is VrrMode prevMode)
                    ArcSyncEngine.Apply(prevMode, prevSnap.LfcEnabled);
                ShowResult((false, Lang.IsRu
                    ? $"Не удалось переключить частоту обновления на {targetHz} Гц."
                    : $"Failed to switch refresh rate to {targetHz} Hz."));
                RefreshDisplayStatus();
                return;
            }

            Cfg.VrrExpectedMode = off60 ? "off60" : mode switch { VrrMode.Stock => "stock", VrrMode.Off => "off", _ => "full" };
            Cfg.VrrExpectedLfc = lfc;
            Cfg.Save();
            RefreshDisplayStatus();
        }

        private void EnsureAutostartEnabled()
        {
            if (Cfg.Autostart && LogonTask.Exists()) return;
            bool ok = !string.IsNullOrEmpty(Environment.ProcessPath) &&
                      LogonTask.Create(Environment.ProcessPath, "--tray", "ClawHub background utilities");
            if (!ok) return;
            Cfg.Autostart = true;
            bool prev = _loading;
            _loading = true;
            ChkAutostart.IsChecked = true;
            _loading = prev;
        }

        private void ChkVrrCheckLogon_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly) return;
            Cfg.VrrCheckOnLogon = ChkVrrCheckLogon.IsChecked == true;
            if (Cfg.VrrCheckOnLogon) EnsureAutostartEnabled();
            Cfg.Save();
        }

        private void BtnResInstall_Click(object sender, RoutedEventArgs e) { ShowResult(DisplayEngine.InstallCustomResolutions()); RefreshDisplayStatus(); }
        private void BtnResRemove_Click(object sender, RoutedEventArgs e) { ShowResult(DisplayEngine.RemoveCustomResolutions()); RefreshDisplayStatus(); }
        private void BtnColorApply_Click(object sender, RoutedEventArgs e) { ShowResult(DisplayEngine.ApplyColorProfile6500K()); RefreshDisplayStatus(); }
        private void BtnColorRestore_Click(object sender, RoutedEventArgs e) { ShowResult(DisplayEngine.RestoreColorProfile()); RefreshDisplayStatus(); }

        // ---- TAB 1: Sleep & Power ----
        private bool RefreshSleepStatus()
        {
            _loading = true;
            try
            {
                _sleepCfg = SleepEngine.LoadConfig();
                var snap = SleepEngine.Query(_sleepCfg);
                if (!snap.Ok) return false;
                _sleepLive = snap.Live;
                _wakeItems = snap.WakeSources;

                bool hibOn = SleepEngine.IsHibernateEnabled();
                PnlEnableHibernate.Visibility = hibOn ? Visibility.Collapsed : Visibility.Visible;
                Hib10.IsEnabled = Hib30.IsEnabled = Hib1h.IsEnabled = Hib2h.IsEnabled = Hib3h.IsEnabled = hibOn;
                BtnActHib.IsEnabled = hibOn;
                ChkHybridSleep.IsEnabled = hibOn;

                SyncTimerButtons();
                BtnActSleep.IsChecked = _sleepLive.ButtonAction == 1;
                BtnActHib.IsChecked = _sleepLive.ButtonAction == 2;
                ChkStandbyNet.IsChecked = _sleepLive.Connectivity != 0;
                ChkRtcWake.IsChecked = _sleepLive.RtcWake != 0;
                ChkHybridSleep.IsChecked = _sleepLive.HybridSleep != 0;

                if (snap.LastSleep != null && snap.LastSleep.Available)
                {
                    double pct = snap.LastSleep.SleepSec > 0 ? snap.LastSleep.HwDripsSec * 100.0 / snap.LastSleep.SleepSec : 0;
                    string src = snap.LastSleep.UnwantedWakes24h.Count > 0 ? snap.LastSleep.UnwantedWakes24h[0].Source : "-";
                    TxtLastSleep.Text = Lang.IsRu
                        ? $"Последний сон: {snap.LastSleep.SleepSec / 60:F0} мин | аппаратный сон {pct:F1}% | переходов: {snap.LastSleep.DripsTransitions} | источник: {src}"
                        : $"Last sleep: {snap.LastSleep.SleepSec / 60:F0} min | hardware sleep {pct:F1}% | transitions: {snap.LastSleep.DripsTransitions} | source: {src}";
                    if (snap.LastSleep.UnwantedWakes24h.Count > 0)
                    {
                        var lines = snap.LastSleep.UnwantedWakes24h.Take(3)
                            .Select(w => $"{w.Timestamp:HH:mm} {w.Source} ({w.Kind})");
                        TxtLastSleepAlert.Text = (Lang.IsRu ? "Пробуждения за 24 ч: " : "Wakes in 24h: ") + string.Join("; ", lines);
                        TxtLastSleepAlert.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        TxtLastSleepAlert.Visibility = Visibility.Collapsed;
                    }
                }
                else
                {
                    TxtLastSleep.Text = Lang.S("NoSleepLog");
                    TxtLastSleepAlert.Visibility = Visibility.Collapsed;
                }

                BtnWakeDisable.IsEnabled = _wakeItems.Count > 0;
                BtnWakeRestore.IsEnabled = _sleepCfg.DisabledWakeSources.Count > 0;
                if (_wakeItems.Count == 0)
                {
                    TxtWakeSources.Text = _sleepCfg.DisabledWakeSources.Count > 0
                        ? (Lang.IsRu
                            ? $"Активных источников пробуждения не найдено (отключено через ClawHub: {_sleepCfg.DisabledWakeSources.Count})."
                            : $"No active wake sources found (disabled by ClawHub: {_sleepCfg.DisabledWakeSources.Count}).")
                        : (Lang.IsRu ? "Активных источников пробуждения не найдено." : "No active wake sources found.");
                }
                else
                {
                    TxtWakeSources.Text = string.Join(", ", _wakeItems.Select(w => w.DisplayName));
                }
                return true;
            }
            catch { return false; }
            finally { _loading = false; }
        }

        private void SyncTimerButtons()
        {
            bool dc = PwrSrcDc.IsChecked == true;
            int slp = dc ? _sleepLive.DcSleepSec : _sleepLive.AcSleepSec;
            int hib = dc ? _sleepLive.DcHibSec : _sleepLive.AcHibSec;

            RadioButton? slpBtn = slp switch { 0 => SlpOff, 300 => Slp5, 600 => Slp10, 1800 => Slp30, _ => null };
            foreach (var b in new[] { SlpOff, Slp5, Slp10, Slp30 }) b.IsChecked = b == slpBtn;

            RadioButton? hibBtn = hib switch { 0 => HibOff, 600 => Hib10, 1800 => Hib30, 3600 => Hib1h, 7200 => Hib2h, 10800 => Hib3h, _ => null };
            foreach (var b in new[] { HibOff, Hib10, Hib30, Hib1h, Hib2h, Hib3h }) b.IsChecked = b == hibBtn;

            if (slpBtn == null || hibBtn == null)
            {
                var parts = new List<string>();
                if (slpBtn == null) parts.Add((Lang.IsRu ? "сон: " : "sleep: ") + FormatDuration(slp));
                if (hibBtn == null) parts.Add((Lang.IsRu ? "гибернация: " : "hibernate: ") + FormatDuration(hib));
                TxtTimerCustom.Text = (Lang.IsRu ? "Фактический таймер Windows: " : "Current Windows timer: ") + string.Join(", ", parts);
                TxtTimerCustom.Visibility = Visibility.Visible;
            }
            else
            {
                TxtTimerCustom.Visibility = Visibility.Collapsed;
            }
        }

        private static string FormatDuration(int sec)
        {
            if (sec <= 0) return Lang.S("Off");
            int h = sec / 3600;
            int m = (sec % 3600) / 60;
            int s = sec % 60;
            var parts = new List<string>(3);
            if (h > 0) parts.Add(Lang.IsRu ? $"{h} ч" : $"{h}h");
            if (m > 0) parts.Add(Lang.IsRu ? $"{m} м" : $"{m}m");
            if (s > 0) parts.Add(Lang.IsRu ? $"{s} с" : $"{s}s");
            return string.Join(" ", parts);
        }

        private void PwrSrc_Changed(object sender, RoutedEventArgs e)
        {
            if (!_loading && SlpOff != null) SyncTimerButtons();
        }

        private void ApplySleepSettings(SleepSettings s)
        {
            var (ok, err) = SleepEngine.Apply(s);
            if (!ok) MessageBox.Show(err ?? "Error", "ClawHub", MessageBoxButton.OK, MessageBoxImage.Warning);
            else
            {
                _sleepCfg.Settings = s.Clone();
                SleepEngine.SaveConfig(_sleepCfg);
            }
            RefreshSleepStatus();
        }

        private void SleepTimer_Click(object sender, RoutedEventArgs e)
        {
            if (_loading || sender is not RadioButton rb || !int.TryParse(rb.Tag?.ToString(), out int sec)) return;
            if (PwrSrcDc.IsChecked == true) _sleepLive.DcSleepSec = sec; else _sleepLive.AcSleepSec = sec;
            ApplySleepSettings(_sleepLive);
        }

        private void HibTimer_Click(object sender, RoutedEventArgs e)
        {
            if (_loading || sender is not RadioButton rb || !int.TryParse(rb.Tag?.ToString(), out int sec)) return;
            if (PwrSrcDc.IsChecked == true) _sleepLive.DcHibSec = sec; else _sleepLive.AcHibSec = sec;
            ApplySleepSettings(_sleepLive);
        }

        private void BtnPowerAction_Click(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            _sleepLive.ButtonAction = BtnActHib.IsChecked == true ? 2 : 1;
            ApplySleepSettings(_sleepLive);
        }

        private void SleepFlag_Click(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            _sleepLive.Connectivity = ChkStandbyNet.IsChecked == true ? 1 : 0;
            _sleepLive.RtcWake = ChkRtcWake.IsChecked == true ? 1 : 0;
            _sleepLive.HybridSleep = ChkHybridSleep.IsChecked == true ? 1 : 0;
            ApplySleepSettings(_sleepLive);
        }

        private void ChkSleepCheckLogon_Click(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly) return;
            Cfg.SleepCheckOnLogon = ChkSleepCheckLogon.IsChecked == true;
            if (Cfg.SleepCheckOnLogon) EnsureAutostartEnabled();
            Cfg.Save();
        }

        private void BtnEnableHibernate_Click(object sender, RoutedEventArgs e)
        {
            var (ok, err) = SleepEngine.EnableHibernateElevated();
            if (!ok) MessageBox.Show(err ?? "Error", "ClawHub", MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshSleepStatus();
        }

        private void BtnWakeDisable_Click(object sender, RoutedEventArgs e)
        {
            if (_wakeItems.Count == 0) return;
            var (ok, err, succeeded) = SleepEngine.DisableWakeSourcesElevated(_wakeItems, _sleepCfg);
            if (succeeded.Count > 0)
            {
                foreach (var w in _wakeItems)
                {
                    if (succeeded.Contains(w.Id) && !_sleepCfg.DisabledWakeSources.Any(d => d.Id == w.Id))
                        _sleepCfg.DisabledWakeSources.Add(new WakeSourceItem { Kind = w.Kind, Id = w.Id, DisplayName = w.DisplayName });
                }
                SleepEngine.SaveConfig(_sleepCfg);
            }
            if (!ok)
                MessageBox.Show(err ?? "Error", "ClawHub", MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshSleepStatus();
        }

        private void BtnWakeRestore_Click(object sender, RoutedEventArgs e)
        {
            if (_sleepCfg.DisabledWakeSources.Count == 0) return;
            var (ok, err, succeeded) = SleepEngine.RestoreWakeSourcesElevated(_sleepCfg.DisabledWakeSources, _sleepCfg);
            if (succeeded.Count > 0)
            {
                _sleepCfg.DisabledWakeSources.RemoveAll(d => succeeded.Contains(d.Id));
                SleepEngine.SaveConfig(_sleepCfg);
            }
            if (!ok)
                MessageBox.Show(err ?? "Error", "ClawHub", MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshSleepStatus();
        }

        private async void BtnSleepRestore_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(Lang.S("SleepResetConfirm"), "ClawHub", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            BtnSleepReset.IsEnabled = false;
            try
            {
                using var p = Process.Start(new ProcessStartInfo("powercfg.exe", "/restoredefaultschemes")
                {
                    UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
                });
                if (p == null)
                {
                    MessageBox.Show(Lang.S("UacFail"), "ClawHub", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                int code = await System.Threading.Tasks.Task.Run(() => { p.WaitForExit(); return p.ExitCode; });
                if (code != 0)
                {
                    MessageBox.Show(Lang.F("ExitCodeErr", code), "ClawHub", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                Cfg.SleepCheckOnLogon = false;
                bool prev = _loading;
                _loading = true;
                ChkSleepCheckLogon.IsChecked = false;
                _loading = prev;
                Cfg.Save();

                if (RefreshSleepStatus())
                {
                    _sleepCfg.Settings = _sleepLive.Clone();
                    SleepEngine.SaveConfig(_sleepCfg);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "ClawHub", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                BtnSleepReset.IsEnabled = true;
            }
        }

        // ---- TAB 2: Ambilight ----
        private void AmbMode_Click(object sender, RoutedEventArgs e) => AmbChanged(sender, e);

        private void SldAmbBright_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtAmbBrightVal != null) TxtAmbBrightVal.Text = $"{(int)SldAmbBright.Value}%";
            AmbChanged(sender, e);
        }

        private void SldAmbSat_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtAmbSatVal != null) TxtAmbSatVal.Text = $"{SldAmbSat.Value:F1}x";
            AmbChanged(sender, e);
        }

        private void SldAmbSmooth_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtAmbSmoothVal != null) TxtAmbSmoothVal.Text = $"{SldAmbSmooth.Value:F2}";
            AmbChanged(sender, e);
        }

        private void BtnSwatch_Click(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly || sender is not Button b || b.Tag is not string hex) return;
            Cfg.Ambilight.ButtonsColor = hex;
            AmbChanged(sender, e);
        }

        private void AmbChanged(object sender, RoutedEventArgs e) => ApplyAmbilightLive(save: true);

        private void ApplyAmbilightLive(bool save)
        {
            if (_loading || _renderOnly) return;
            var a = Cfg.Ambilight;
            a.Enabled = ChkAmbilightOn.IsChecked == true;
            a.Mode = AmbVibrant.IsChecked == true ? LightMode.Vibrant
                : AmbStatic.IsChecked == true ? LightMode.Static
                : AmbButtons.IsChecked == true ? LightMode.Buttons
                : LightMode.Ambient;
            a.Fps = AmbFps15.IsChecked == true ? 15 : AmbFps60.IsChecked == true ? 60 : 30;
            a.BrightnessSource = AmbBrightManual.IsChecked == true ? BrightnessSource.Manual : BrightnessSource.Display;
            a.Brightness = (int)SldAmbBright.Value;
            a.Saturation = Math.Round(SldAmbSat.Value, 1);
            a.Smoothness = Math.Round(SldAmbSmooth.Value, 2);
            a.OnBattery = AmbBatNormal.IsChecked == true ? BatteryPolicy.Normal
                : AmbBatOff.IsChecked == true ? BatteryPolicy.Off
                : BatteryPolicy.Eco;
            a.Clamp();
            if (save) Cfg.Save();
            if (AppRef.Ambilight != null) AppRef.Ambilight.Settings = a.Clone();
            UpdateAmbilightColorButtons();
        }

        private void UpdateAmbilightColorButtons()
        {
            var a = Cfg.Ambilight;
            bool isStatic = a.Mode == LightMode.Static;
            bool isButtons = a.Mode == LightMode.Buttons;
            AmbFpsBlock.Visibility = (!isStatic && !isButtons) ? Visibility.Visible : Visibility.Collapsed;
            SldAmbSat.IsEnabled = !isStatic && !isButtons;
            SldAmbSmooth.IsEnabled = !isStatic && !isButtons;
            AmbColorRow.Visibility = (isStatic || isButtons) ? Visibility.Visible : Visibility.Collapsed;
            PickLeftCtrl.Visibility = isStatic ? Visibility.Visible : Visibility.Collapsed;
            BtnJoyCon.Visibility = isStatic ? Visibility.Visible : Visibility.Collapsed;
            AmbSwatches.Visibility = isButtons ? Visibility.Visible : Visibility.Collapsed;
            PickLeftCtrl.SetHex(a.StaticLeft ?? a.StaticColor);
            PickRightCtrl.SetHex(isButtons ? (a.ButtonsColor ?? a.StaticColor) : (a.StaticRight ?? a.StaticColor));
        }

        private void BtnJoyCon_Click(object sender, RoutedEventArgs e)
        {
            AmbStatic.IsChecked = true;
            Cfg.Ambilight.Mode = LightMode.Static;
            Cfg.Ambilight.StaticLeft = AmbilightSettings.JoyConBlue;
            Cfg.Ambilight.StaticRight = AmbilightSettings.JoyConRed;
            AmbChanged(sender, e);
        }

        private void UpdateAmbilightPreview()
        {
            var eng = AppRef.Ambilight;
            if (eng == null) return;
            for (int i = 0; i < 9; i++)
            {
                byte r = (byte)Math.Clamp((int)eng.Current[i * 3], 0, 255);
                byte g = (byte)Math.Clamp((int)eng.Current[i * 3 + 1], 0, 255);
                byte b = (byte)Math.Clamp((int)eng.Current[i * 3 + 2], 0, 255);
                if (_ledBrushes[i] != null) _ledBrushes[i].Color = Color.FromRgb(r, g, b);
            }
            bool staticMode = eng.Settings.Mode is LightMode.Static or LightMode.Buttons;
            TxtAmbStatus.Text = eng.Status switch
            {
                EngineStatus.Off => Lang.IsRu ? "Статус: выключена" : "Status: off",
                EngineStatus.PausedLocked => Lang.IsRu ? "Пауза: экран заблокирован" : "Paused: locked",
                EngineStatus.PausedScreenOff => Lang.IsRu ? "Пауза: экран погашен" : "Paused: screen off",
                EngineStatus.OffOnBattery => Lang.IsRu ? "Выключена (питание от батареи)" : "Off (on battery)",
                EngineStatus.EcoOnBattery => staticMode
                    ? (Lang.IsRu ? "Работает: статическая подсветка (от батареи)" : "Running: static lighting (on battery)")
                    : (Lang.IsRu ? "Работает: Эко-режим от батареи (10 FPS)" : "Running: Eco on battery (10 FPS)"),
                EngineStatus.CaptureUnavailable => Lang.IsRu ? "Ожидание захвата экрана..." : "Waiting for screen capture...",
                EngineStatus.LedNotFound => Lang.IsRu ? "Контроллер MSI Claw не найден" : "MSI Claw controller not found",
                _ when eng.Settings.Mode == LightMode.Buttons => Lang.IsRu ? "Работает: подсветка кнопок ABXY" : "Running: ABXY button lighting",
                _ when eng.Settings.Mode == LightMode.Static => Lang.IsRu ? "Работает: статический цвет" : "Running: static color",
                _ => Lang.IsRu ? "Работает: захват экрана и подсветка" : "Running: screen capture & lighting"
            };
        }

        // ---- TAB 3: Input & System ----
        private void ChkInputOption_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly) return;
            if (sender == ChkAutoRotate && ChkAutoRotate.IsChecked == true && !InputEngine.IsAutoRotateProvisioned())
            {
                if (!InputEngine.ProvisionAutoRotateElevated())
                {
                    _loading = true;
                    ChkAutoRotate.IsChecked = false;
                    _loading = false;
                }
            }
            Cfg.HapticsEnabled = ChkHaptics.IsChecked == true;
            PnlHapticStrength.IsEnabled = Cfg.HapticsEnabled;
            Cfg.ExplorerNavEnabled = ChkExplorerNav.IsChecked == true;
            Cfg.DesktopNavEnabled = ChkDesktopNav.IsChecked == true;
            Cfg.AutoRotateEnabled = ChkAutoRotate.IsChecked == true;
            Cfg.Save();
            AppRef.Input?.UpdateSettings(Cfg);
            RefreshRotateStatus();
        }

        private void HapStrength_Click(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly) return;
            Cfg.HapticStrength = HapSoft.IsChecked == true ? 0 : HapStrong.IsChecked == true ? 2 : 1;
            Cfg.Save();
            AppRef.Input?.UpdateSettings(Cfg);
            AppRef.Input?.Pulse();
        }

        private void BtnTestPulse_Click(object sender, RoutedEventArgs e) => AppRef.Input?.Pulse();

        private void BtnOptimizeGitHub_Click(object sender, RoutedEventArgs e) =>
            Process.Start(new ProcessStartInfo("https://github.com/carbonumbrella/optimize-handheld") { UseShellExecute = true });

        private void ChkAutostart_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly) return;
            bool on = ChkAutostart.IsChecked == true;
            bool ok = on
                ? (!string.IsNullOrEmpty(Environment.ProcessPath) && LogonTask.Create(Environment.ProcessPath, "--tray", "ClawHub background utilities"))
                : LogonTask.Delete();
            if (!ok)
            {
                _loading = true;
                ChkAutostart.IsChecked = !on;
                _loading = false;
                return;
            }
            Cfg.Autostart = on;
            Cfg.Save();
        }

        private void ChkMinToTray_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly) return;
            Cfg.MinimizeToTray = ChkMinToTray.IsChecked == true;
            Cfg.Save();
        }

        private static void ShowResult((bool Ok, string Message) res)
        {
            MessageBox.Show(res.Message, "ClawHub", MessageBoxButton.OK, res.Ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
    }
}
