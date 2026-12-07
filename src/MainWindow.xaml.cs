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
        private bool _loading;
        private AppConfig _sleepCfg = new();
        private SleepSettings _sleepLive = SleepEngine.Preset(SleepProfile.Portable);
        private List<WakeSourceItem> _wakeItems = new();

        public int TabCount => 4;

        public MainWindow() : this(false) { }

        public MainWindow(bool renderOnly)
        {
            _renderOnly = renderOnly;
            InitializeComponent();
            BuildLedPreview();
            PickLeftCtrl.ColorChanged += hex => { if (_loading || _renderOnly) return; Cfg.Ambilight.StaticLeft = hex; AmbChanged(this, new RoutedEventArgs()); };
            PickRightCtrl.ColorChanged += hex => { if (_loading || _renderOnly) return; if (Cfg.Ambilight.Mode == LightMode.Buttons) Cfg.Ambilight.ButtonsColor = hex; else Cfg.Ambilight.StaticRight = hex; AmbChanged(this, new RoutedEventArgs()); };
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
                RefreshLegacyStatus();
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
                ChkExplorerNav.IsChecked = c.ExplorerNavEnabled;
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
                RefreshLegacyStatus();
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
            try
            {
                var snap = ArcSyncEngine.Query();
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
                        VrrMode.Off => Lang.S("VrrOff"),
                        _ => "?"
                    };
                    TxtVrrStatus.Text = Lang.IsRu
                        ? $"Режим: {modeStr} | LFC: {lfcStr} | Диапазон: {snap.ActiveMinHz:F0}..{snap.ActiveMaxHz:F0} Гц"
                        : $"Mode: {modeStr} | LFC: {lfcStr} | Range: {snap.ActiveMinHz:F0}..{snap.ActiveMaxHz:F0} Hz";
                }
                var fallback = Cfg.VrrExpectedMode switch { "stock" => VrrMode.Stock, "off" => VrrMode.Off, _ => VrrMode.Full };
                var shownMode = snap.DetectedMode ?? fallback;
                Vrr48.IsChecked = shownMode == VrrMode.Full;
                Vrr60.IsChecked = shownMode == VrrMode.Stock;
                VrrOff.IsChecked = shownMode == VrrMode.Off;
                ChkLfc.IsChecked = snap.D3dOk ? snap.LfcEnabled : Cfg.VrrExpectedLfc;
            }
            catch (Exception ex)
            {
                TxtVrrStatus.Text = ex.Message;
            }

            TxtResStatus.Text = DisplayEngine.IsCustomResolutionInstalled()
                ? (Lang.IsRu ? "EDID_OVERRIDE: 1600x1000 и 1536x960 установлены" : "EDID_OVERRIDE: 1600x1000 & 1536x960 installed")
                : (Lang.IsRu ? "EDID_OVERRIDE: не установлено (штатные разрешения)" : "EDID_OVERRIDE: not installed (stock modes)");
            RefreshRotateStatus();
        }

        private void RefreshRotateStatus()
        {
            bool prov = InputEngine.IsAutoRotateProvisioned();
            bool unl = InputEngine.IsRotationUnlocked();
            TxtRotateStatus.Text = !prov
                ? (Lang.IsRu ? "Требуется включение датчика автоповорота в реестре (SlateEnable)" : "Windows auto-rotate registry flags not provisioned")
                : unl
                    ? (Lang.IsRu ? "Системный замок: разблокирован (поворот активен)" : "System lock: unlocked")
                    : (Lang.IsRu ? "Системный замок: заблокирован в быстрых настройках Windows" : "System lock: locked in Windows Quick Settings");
        }

        private void BtnVrrApply_Click(object sender, RoutedEventArgs e)
        {
            VrrMode mode = Vrr48.IsChecked == true ? VrrMode.Full : Vrr60.IsChecked == true ? VrrMode.Stock : VrrMode.Off;
            bool lfc = ChkLfc.IsChecked == true;
            var (ok, msg, _) = ArcSyncEngine.Apply(mode, lfc);
            if (ok && !_renderOnly)
            {
                Cfg.VrrExpectedMode = mode switch { VrrMode.Stock => "stock", VrrMode.Off => "off", _ => "full" };
                Cfg.VrrExpectedLfc = lfc;
                Cfg.Save();
            }
            ShowResult((ok, msg));
            RefreshDisplayStatus();
        }

        private void BtnVrrDefault_Click(object sender, RoutedEventArgs e)
        {
            var (ok, msg, _) = ArcSyncEngine.Apply(VrrMode.Stock, true);
            if (ok && !_renderOnly) { Cfg.VrrExpectedMode = "stock"; Cfg.VrrExpectedLfc = true; Cfg.Save(); }
            ShowResult((ok, msg));
            RefreshDisplayStatus();
        }

        private void ChkVrrCheckLogon_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly) return;
            Cfg.VrrCheckOnLogon = ChkVrrCheckLogon.IsChecked == true;
            Cfg.Save();
        }

        private void BtnResInstall_Click(object sender, RoutedEventArgs e) { ShowResult(DisplayEngine.InstallCustomResolutions()); RefreshDisplayStatus(); }
        private void BtnResRemove_Click(object sender, RoutedEventArgs e) { ShowResult(DisplayEngine.RemoveCustomResolutions()); RefreshDisplayStatus(); }
        private void BtnColorApply_Click(object sender, RoutedEventArgs e) => ShowResult(DisplayEngine.ApplyColorProfile6500K());
        private void BtnColorRestore_Click(object sender, RoutedEventArgs e) => ShowResult(DisplayEngine.RestoreColorProfile());

        // ---- TAB 1: Sleep & Power ----
        private void RefreshSleepStatus()
        {
            _loading = true;
            try
            {
                _sleepCfg = SleepEngine.LoadConfig();
                var snap = SleepEngine.Query(_sleepCfg);
                _sleepLive = snap.Live;
                _wakeItems = snap.WakeSources;

                var detected = SleepEngine.DetectProfile(_sleepLive);
                ProfPortable.IsChecked = detected == SleepProfile.Portable;
                ProfHibernate.IsChecked = detected == SleepProfile.HibernateOnly;
                ProfAlways.IsChecked = detected == SleepProfile.SleepEverywhere;
                ProfCustom.IsChecked = detected == SleepProfile.Custom;

                bool hibOn = SleepEngine.IsHibernateEnabled();
                BtnEnableHibernate.Visibility = hibOn ? Visibility.Collapsed : Visibility.Visible;
                TxtSleepStatus.Text = Lang.IsRu
                    ? $"Гибернация: {(hibOn ? "вкл" : "выкл")} | АКБ: сон {_sleepLive.DcSleepSec / 60}м, гиберн. {_sleepLive.DcHibSec / 60}м | Сеть: сон {_sleepLive.AcSleepSec / 60}м"
                    : $"Hibernate: {(hibOn ? "on" : "off")} | DC: sleep {_sleepLive.DcSleepSec / 60}m, hib {_sleepLive.DcHibSec / 60}m | AC: sleep {_sleepLive.AcSleepSec / 60}m";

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
                        ? $"Последний сон: {snap.LastSleep.SleepSec / 60:F0} мин | HwDrips {pct:F1}% | переходов SoC: {snap.LastSleep.DripsTransitions} | источник: {src}"
                        : $"Last sleep: {snap.LastSleep.SleepSec / 60:F0} min | HwDrips {pct:F1}% | SoC transitions: {snap.LastSleep.DripsTransitions} | source: {src}";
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

                var visibleWake = _wakeItems.Where(w => !w.Ignored).ToList();
                TxtWakeSources.Text = visibleWake.Count == 0
                    ? (Lang.IsRu ? "Активных источников пробуждения (wake_armed / WakeToRun) не найдено." : "No active wake sources found.")
                    : string.Join(", ", visibleWake.Select(w => w.DisplayName));
            }
            catch { }
            finally { _loading = false; }
        }

        private void SyncTimerButtons()
        {
            bool dc = PwrSrcDc.IsChecked == true;
            int slp = dc ? _sleepLive.DcSleepSec : _sleepLive.AcSleepSec;
            int hib = dc ? _sleepLive.DcHibSec : _sleepLive.AcHibSec;
            (slp switch { 300 => Slp5, 600 => Slp10, 1800 => Slp30, _ => SlpOff }).IsChecked = true;
            (hib switch { 600 => Hib10, 1800 => Hib30, 3600 => Hib1h, 7200 => Hib2h, 10800 => Hib3h, _ => HibOff }).IsChecked = true;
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

        private void BtnSleepPortable_Click(object sender, RoutedEventArgs e) => ApplySleepSettings(SleepEngine.Preset(SleepProfile.Portable));
        private void BtnSleepHibernate_Click(object sender, RoutedEventArgs e) => ApplySleepSettings(SleepEngine.Preset(SleepProfile.HibernateOnly));
        private void BtnSleepAlways_Click(object sender, RoutedEventArgs e) => ApplySleepSettings(SleepEngine.Preset(SleepProfile.SleepEverywhere));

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
            var targets = _wakeItems.Where(w => !w.Ignored).ToList();
            if (targets.Count == 0) return;
            var (ok, err) = SleepEngine.DisableWakeSourcesElevated(targets);
            if (!ok) MessageBox.Show(err ?? "Error", "ClawHub", MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshSleepStatus();
        }

        private void BtnWakeHide_Click(object sender, RoutedEventArgs e)
        {
            foreach (var w in _wakeItems.Where(w => !w.Ignored))
                if (!_sleepCfg.IgnoredWakeSources.Contains(w.Id)) _sleepCfg.IgnoredWakeSources.Add(w.Id);
            SleepEngine.SaveConfig(_sleepCfg);
            RefreshSleepStatus();
        }

        private void BtnWakeUnhide_Click(object sender, RoutedEventArgs e)
        {
            _sleepCfg.IgnoredWakeSources.Clear();
            SleepEngine.SaveConfig(_sleepCfg);
            RefreshSleepStatus();
        }

        private void BtnExportPs1_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog { FileName = "claw-sleep-profile.ps1", Filter = "PowerShell (*.ps1)|*.ps1" };
            if (dlg.ShowDialog() == true)
            {
                File.WriteAllText(dlg.FileName, SleepEngine.GenerateScript(_sleepLive, _wakeItems));
                MessageBox.Show(dlg.FileName, "ClawHub", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void BtnSleepRestore_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo("powercfg.exe", "/restoredefaultschemes")
                {
                    UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
                });
                p?.WaitForExit(10000);
            }
            catch { }
            RefreshSleepStatus();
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

        private void AmbChanged(object sender, RoutedEventArgs e)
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
            Cfg.Save();
            if (AppRef.Ambilight != null) AppRef.Ambilight.Settings = a.Clone();
            UpdateAmbilightColorButtons();
        }

        private void UpdateAmbilightColorButtons()
        {
            var a = Cfg.Ambilight;
            bool isStatic = a.Mode == LightMode.Static;
            bool isButtons = a.Mode == LightMode.Buttons;
            AmbFpsBlock.Visibility = (!isStatic && !isButtons) ? Visibility.Visible : Visibility.Collapsed;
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
            TxtAmbStatus.Text = eng.Status switch
            {
                EngineStatus.Off => Lang.IsRu ? "Статус: выключена" : "Status: off",
                EngineStatus.PausedLocked => Lang.IsRu ? "Пауза: экран заблокирован" : "Paused: locked",
                EngineStatus.PausedScreenOff => Lang.IsRu ? "Пауза: экран погашен" : "Paused: screen off",
                EngineStatus.OffOnBattery => Lang.IsRu ? "Выключена (питание от батареи)" : "Off (on battery)",
                EngineStatus.EcoOnBattery => Lang.IsRu ? "Работает: Эко-режим от батареи (10 FPS)" : "Running: Eco on battery (10 FPS)",
                EngineStatus.CaptureUnavailable => Lang.IsRu ? "Ожидание захвата экрана DXGI..." : "Waiting for DXGI capture...",
                EngineStatus.LedNotFound => Lang.IsRu ? "Контроллер MSI Claw HID не найден" : "MSI Claw HID controller not found",
                _ => Lang.IsRu ? "Работает: захват DXGI + HID 0x0F" : "Running: DXGI capture + HID 0x0F"
            };
        }

        // ---- TAB 3: Input & System ----
        private void ChkInputOption_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly) return;
            Cfg.HapticsEnabled = ChkHaptics.IsChecked == true;
            Cfg.ExplorerNavEnabled = ChkExplorerNav.IsChecked == true;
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
            Cfg.Autostart = on;
            Cfg.Save();
            if (on)
            {
                string? exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe))
                    LogonTask.Create(exe, "--tray", "ClawHub background utilities");
            }
            else
            {
                LogonTask.Delete();
            }
        }

        private void ChkMinToTray_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly) return;
            Cfg.MinimizeToTray = ChkMinToTray.IsChecked == true;
            Cfg.Save();
        }

        private void RefreshLegacyStatus()
        {
            var list = MigrationEngine.Scan();
            if (list.Count == 0)
            {
                TxtLegacyStatus.Text = Lang.IsRu
                    ? "Отдельные утилиты не обнаружены."
                    : "No standalone utilities detected.";
                return;
            }
            TxtLegacyStatus.Text = string.Join("\n", list.Select(a =>
            {
                var parts = new List<string>
                {
                    a.ProcessRunning ? (Lang.IsRu ? "запущен" : "running") : (Lang.IsRu ? "остановлен" : "stopped")
                };
                if (a.TaskExists) parts.Add(Lang.IsRu ? "автозапуск" : "task");
                if (a.Installed) parts.Add(Lang.IsRu ? "установлен" : "installed");
                return $"{a.Name}: {string.Join(", ", parts)}";
            }));
        }

        private void BtnScanLegacy_Click(object sender, RoutedEventArgs e) => RefreshLegacyStatus();

        private void BtnStopLegacy_Click(object sender, RoutedEventArgs e)
        {
            int n = MigrationEngine.StopAndDisableTasks();
            RefreshLegacyStatus();
            MessageBox.Show(
                Lang.IsRu ? $"Выполнено действий: {n}" : $"Actions completed: {n}",
                "ClawHub", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private static void ShowResult((bool Ok, string Message) res)
        {
            MessageBox.Show(res.Message, "ClawHub", MessageBoxButton.OK, res.Ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
    }
}
