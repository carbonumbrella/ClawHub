using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ClawHub
{
    public partial class MainWindow : Window
    {
        private readonly bool _renderOnly;
        private readonly DispatcherTimer _ambTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
        private readonly DispatcherTimer _sleepTelemetryTimer = new() { Interval = TimeSpan.FromSeconds(10) };
        private bool _readingSleepTelemetry;
        private readonly SolidColorBrush[] _ledBrushes = new SolidColorBrush[9];
        private bool _loading = true;
        private AppConfig _sleepCfg = new();
        private SleepSettings _sleepLive = SleepEngine.Preset(SleepProfile.Portable);
        private List<WakeSourceItem> _wakeItems = new();
        private SystemSnapshot _powerStatus = new();
        private SleepTelemetry _lastSleep = new();
        private ClawTweaksState _clawTweaks;
        private uint _vrrLowerRefreshHz;

        public int TabCount => 4;
        private bool _operationRunning;
        private TaskCompletionSource<bool>? _dialogResponse;
        internal bool IsBusy => _operationRunning || _dialogResponse != null;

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
                InitializeGamepadNavigation();
                Activated += async (_, _) =>
                {
                    if (IsLoaded && !IsBusy && !_loading && SleepPanel.IsVisible)
                        await RefreshAdaptiveAsync(SleepEngine.IsHibernateEnabled());
                };
                if (HidLeds.IsCurrentModelTested()) TxtAmbCompatibility.Visibility = Visibility.Collapsed;
                _ambTimer.Tick += (_, _) => UpdateAmbilightPreview();
                _sleepTelemetryTimer.Tick += (_, _) => RefreshSleepTelemetryIfVisible();
                SleepPanel.IsVisibleChanged += (_, _) => UpdateSleepTelemetryTimer();
                StateChanged += (_, _) => UpdateSleepTelemetryTimer();
                IsVisibleChanged += (_, _) =>
                {
                    if (IsVisible) { UpdateAmbilightPreview(); _ambTimer.Start(); }
                    else _ambTimer.Stop();
                };
            }

            LoadFromConfig();
            RefreshAllTexts();
            if (!_renderOnly) Loaded += OnFirstLoad;
        }

        private async void OnFirstLoad(object sender, RoutedEventArgs e)
        {
            Loaded -= OnFirstLoad;
            await RunBusyAsync(async () =>
            {
                await AppRef.LogonChecks;
                await RefreshStatusAsync();
            });
            await ShowSleepWelcomeAsync();
        }

        private async Task ShowSleepWelcomeAsync()
        {
            if (Cfg.SleepWelcomeSeen || AppRef.ExitRequested) return;

            await ShowDialogAsync(Lang.S("SleepWelcomeTitle"), Lang.S("SleepWelcomeMessage"),
                success: false, confirmation: false, acceptKey: "DialogGotIt", information: true,
                messageMaxHeight: 320);
            if (AppRef.ExitRequested) return;

            await RunBusyAsync(() =>
            {
                Cfg.SleepWelcomeSeen = true;
                Cfg.Save();
                return Task.CompletedTask;
            });
        }

        private async Task RunBusyAsync(Func<Task> operation)
        {
            if (IsBusy || _renderOnly || AppRef.ExitRequested || Dispatcher.HasShutdownStarted) return;
            var previousFocus = Keyboard.FocusedElement;
            var rotation = (RotateTransform)BusySpinner.RenderTransform;
            _operationRunning = true;
            WindowContent.IsEnabled = false;
            try
            {
                Task work = operation();
                if (!work.IsCompleted && await Task.WhenAny(work, Task.Delay(180)) != work && !work.IsCompleted && _dialogResponse == null)
                {
                    BusyOverlay.Visibility = Visibility.Visible;
                    BusyOverlay.Focus();
                    if (SystemParameters.ClientAreaAnimation)
                        rotation.BeginAnimation(RotateTransform.AngleProperty,
                            new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(850))
                            { RepeatBehavior = RepeatBehavior.Forever });
                }
                await work;
            }
            catch (Exception ex)
            {
                await ShowResultAsync((false, ex.Message));
            }
            finally
            {
                rotation.BeginAnimation(RotateTransform.AngleProperty, null);
                BusyOverlay.Visibility = Visibility.Collapsed;
                WindowContent.IsEnabled = true;
                _operationRunning = false;
                if (IsActive && previousFocus is UIElement { IsEnabled: true, IsVisible: true })
                    Keyboard.Focus(previousFocus);
                AppRef.CompleteWindowOperation();
            }
        }

        private async Task RefreshStatusAsync()
        {
            await RefreshDisplayStatusAsync();
            await RefreshSleepStatusAsync();
        }

        private App AppRef => (App)Application.Current;
        private HubSettings Cfg => _renderOnly ? new HubSettings() : AppRef.Config;

        private void BuildLedPreview()
        {
            for (int i = 0; i < 9; i++)
            {
                var brush = new SolidColorBrush(Color.FromRgb(40, 40, 48));
                _ledBrushes[i] = brush;
                var b = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Margin = new Thickness(3, 0, 3, 0),
                    Background = brush
                };
                // The HID order is right stick, left stick, then ABXY.
                var group = i switch { < 4 => RightStickPreview, < 8 => LeftStickPreview, _ => ButtonsPreview };
                group.Children.Add(b);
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
            UpdateSleepHelp();
            if (!_renderOnly && IsLoaded && !IsBusy)
                _ = RunBusyAsync(RefreshStatusAsync);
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
            if (SleepPanel == null || index < 0 || index >= TabCount) return;
            _currentTab = index;
            SleepPage.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            DisplayPanel.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
            Panel2.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
            Panel3.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
            RadioButton[] tabs = [NavTab0, NavTab1, NavTab2, NavTab3];
            if (tabs[index] != null) tabs[index].IsChecked = true;
        }

        // ---- TAB 1: Display & VRR ----
        private (float MonitorMin, float MonitorMax, float Min, float Max)? _lastStockRange;

        private static string FormatVrrRange(float min, float max) =>
            float.IsFinite(min) && float.IsFinite(max) && min > 0 && max >= min ? $"{min:0.##}–{max:0.##}" : "";

        private static string FormatVSyncLimits(uint hz)
        {
            uint[] divisors = hz == 60 ? [1, 2] : [1, 2, 3, 4];
            var limits = divisors.Where(divisor => hz % divisor == 0).Select(divisor => hz / divisor);
            return Lang.F("VrrVSyncLimits", hz, string.Join(", ", limits));
        }

        private void UpdateVrrLabels(DriverSnapshot snap, uint maxHz, uint lowerHz)
        {
            string fullRange = snap.ControlLibOk ? FormatVrrRange(snap.MonMinHz, snap.MonMaxHz) : "";
            string activeRange = snap.ControlLibOk ? FormatVrrRange(snap.ActiveMinHz, snap.ActiveMaxHz) : "";
            if (snap.DetectedMode == VrrMode.Full && activeRange.Length > 0) fullRange = activeRange;
            string stockRange = "";
            if (snap.ControlLibOk)
            {
                if (snap.DetectedMode == VrrMode.Stock && activeRange.Length > 0)
                    _lastStockRange = (snap.MonMinHz, snap.MonMaxHz, snap.ActiveMinHz, snap.ActiveMaxHz);

                if (_lastStockRange is { } stock && stock.MonitorMin == snap.MonMinHz && stock.MonitorMax == snap.MonMaxHz)
                    stockRange = FormatVrrRange(stock.Min, stock.Max);
                else if (snap.MonMinHz > 0 && snap.MonMaxHz >= snap.MonMinHz)
                    stockRange = FormatVrrRange(Math.Max(snap.MonMinHz, snap.MonMaxHz / 2), snap.MonMaxHz);
            }
            Vrr48.Content = fullRange.Length > 0 ? $"{Lang.S("VrrFull")} {fullRange}" : Lang.S("VrrFull");
            Vrr60.Content = stockRange.Length > 0 ? $"{Lang.S("VrrStock")} {stockRange}" : Lang.S("VrrStock");
            VrrOff.Content = maxHz > 0 ? $"{Lang.S("VrrOff")} ({maxHz})" : Lang.S("VrrOff");
            _vrrLowerRefreshHz = lowerHz;
            VrrOffLower.Content = $"{Lang.S("VrrOff")} ({lowerHz})";
            VrrOffLower.Visibility = lowerHz > 0 ? Visibility.Visible : Visibility.Collapsed;
            VrrOffLower.IsEnabled = snap.ControlLibOk && lowerHz > 0;

            string help = Lang.S("TipVrr");
            if (snap.ControlLibOk && maxHz > 0)
                help += "\n" + FormatVSyncLimits(maxHz);
            if (VrrOffLower.IsEnabled)
                help += "\n" + FormatVSyncLimits(lowerHz);
            VrrHelp.SetCurrentValue(HelpTip.TextProperty, help);
        }

        private async Task RefreshDisplayStatusAsync()
        {
            _loading = true;
            try
            {
                var (snap, rates) = await Task.Run(() => (ArcSyncEngine.Query(), DisplayEngine.GetRefreshRates()));
                var (hz, maxHz, lowerHz, has60) = rates;
                UpdateVrrLabels(snap, maxHz, lowerHz);
                string range = FormatVrrRange(snap.ActiveMinHz, snap.ActiveMaxHz);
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
                        VrrMode.Off => hz > 0 ? $"{Lang.S("VrrOff")} ({hz})" : Lang.S("VrrOff"),
                        _ => "?"
                    };
                    TxtVrrStatus.Text = Lang.IsRu ? $"Режим: {modeStr} | LFC: {lfcStr}" : $"Mode: {modeStr} | LFC: {lfcStr}";
                    if (snap.DetectedMode != VrrMode.Off && range.Length > 0)
                        TxtVrrStatus.Text += Lang.IsRu ? $" | Диапазон: {range} Гц" : $" | Range: {range} Hz";
                }
                var shownMode = snap.DetectedMode ?? Cfg.ExpectedVrrMode;
                uint shownHz = snap.ControlLibOk ? hz : Cfg.GetExpectedRefreshRate(maxHz, lowerHz, has60);
                Vrr48.IsChecked = shownMode == VrrMode.Full;
                Vrr60.IsChecked = shownMode == VrrMode.Stock;
                VrrOff.IsChecked = shownMode == VrrMode.Off && maxHz > 0 && shownHz == maxHz;
                VrrOffLower.IsChecked = shownMode == VrrMode.Off && lowerHz > 0 && shownHz == lowerHz;
                ChkLfc.IsChecked = snap.D3dOk ? snap.LfcEnabled : Cfg.VrrExpectedLfc;

                Vrr48.IsEnabled = snap.ControlLibOk;
                Vrr60.IsEnabled = snap.ControlLibOk;
                VrrOff.IsEnabled = snap.ControlLibOk;
                ChkLfc.IsEnabled = snap.ControlLibOk && snap.D3dOk && shownMode != VrrMode.Off;
            }
            catch (Exception ex)
            {
                TxtVrrStatus.Text = ex.Message;
            }
            finally { _loading = false; }

            var (resInst, canRemove, colInst, colRegistered, widget) = await Task.Run(() => (
                DisplayEngine.IsCustomResolutionInstalled(), DisplayEngine.CanRemoveCustomResolutions(),
                DisplayEngine.IsColorProfileInstalled(), DisplayEngine.IsColorProfileRegistered(),
                ClawTweaksResolutionPatch.GetState()));
            TxtResStatus.Text = resInst
                ? (Lang.IsRu ? "1600x1000 и 1536x960: настроены" : "1600x1000 & 1536x960: configured")
                : (Lang.IsRu ? "1600x1000 и 1536x960: не установлены" : "1600x1000 & 1536x960: not installed");
            BtnResInstall.IsEnabled = !resInst;
            BtnResRemove.IsEnabled = canRemove;
            RefreshClawTweaksRow(resInst, widget);

            BtnColorApply.IsEnabled = !colInst;
            BtnColorRemove.IsEnabled = colRegistered;
            RefreshRotateStatus();
        }

        private void RefreshClawTweaksRow(bool resolutionsConfigured, ClawTweaksState state)
        {
            _clawTweaks = state;
            ClawTweaksRow.Visibility = state == ClawTweaksState.Missing ? Visibility.Collapsed : Visibility.Visible;
            BtnClawTweaks.IsEnabled = resolutionsConfigured && state is ClawTweaksState.Ready or ClawTweaksState.Patched;
            BtnClawTweaks.Content = Lang.S(state == ClawTweaksState.Patched ? "ClawTweaksUndo" : "ClawTweaksAdd");
            TxtClawTweaksStatus.Text = Lang.S(!resolutionsConfigured ? "ClawTweaksNeedsModes" : state switch
            {
                ClawTweaksState.NotReady => "ClawTweaksMissing",
                ClawTweaksState.Patched => "ClawTweaksPatched",
                ClawTweaksState.AlreadySupported => "ClawTweaksAlreadySupported",
                ClawTweaksState.Unsupported => "ClawTweaksUnsupported",
                _ => "ClawTweaksHelp"
            });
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

        private async void VrrOption_Click(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly || IsBusy) return;
            bool offLower = VrrOffLower.IsChecked == true;
            uint requestedLowerHz = _vrrLowerRefreshHz;
            VrrMode mode = Vrr48.IsChecked == true ? VrrMode.Full
                : Vrr60.IsChecked == true ? VrrMode.Stock
                : VrrMode.Off;
            bool lfc = ChkLfc.IsChecked == true;

            await RunBusyAsync(async () =>
            {
                var (ok, message) = await Task.Run(() =>
                {
                    var (_, maxHz, lowerHz, _) = DisplayEngine.GetRefreshRates();
                    if (offLower && (lowerHz == 0 || lowerHz != requestedLowerHz))
                        return (false, Lang.S("VrrRefreshModesChanged"));
                    return ArcSyncEngine.Apply(mode, lfc, offLower ? lowerHz : maxHz);
                });
                if (ok)
                {
                    Cfg.VrrExpectedMode = offLower ? "off-low" : mode switch
                    {
                        VrrMode.Stock => "stock", VrrMode.Off => "off", _ => "full"
                    };
                    Cfg.VrrExpectedLfc = lfc;
                    Cfg.Save();
                }
                await RefreshDisplayStatusAsync();
                if (!ok) await ShowResultAsync((false, message));
            });
        }

        private async Task EnsureAutostartEnabledAsync()
        {
            bool autostart = Cfg.Autostart;
            bool ok = await Task.Run(() => (autostart && LogonTask.Exists()) ||
                (!string.IsNullOrEmpty(Environment.ProcessPath) &&
                 LogonTask.Create(Environment.ProcessPath, "--tray", "ClawHub background utilities")));
            if (!ok) return;
            Cfg.Autostart = true;
            bool prev = _loading;
            _loading = true;
            ChkAutostart.IsChecked = true;
            _loading = prev;
        }

        private async void ChkVrrCheckLogon_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly || IsBusy) return;
            await RunBusyAsync(async () =>
            {
                Cfg.VrrCheckOnLogon = ChkVrrCheckLogon.IsChecked == true;
                if (Cfg.VrrCheckOnLogon) await EnsureAutostartEnabledAsync();
                Cfg.Save();
            });
        }

        private async void BtnResInstall_Click(object sender, RoutedEventArgs e) =>
            await RunDisplayOperationAsync(DisplayEngine.InstallCustomResolutions);
        private async void BtnResRemove_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy) return;
            bool restore = _clawTweaks == ClawTweaksState.Patched;
            if (restore && !await ShowDialogAsync(Lang.S("ClawTweaksRemoveTitle"), Lang.S("ClawTweaksRemoveConfirm"),
                success: false, confirmation: true, acceptKey: "BtnResRemove")) return;

            await RunDisplayOperationAsync(() =>
            {
                string? widgetMessage = null;
                if (restore)
                {
                    var widget = ClawTweaksResolutionPatch.Change(restore: true);
                    if (!widget.Ok) return widget;
                    widgetMessage = widget.Message;
                }

                var result = DisplayEngine.RemoveCustomResolutions();
                return (result.Ok, widgetMessage == null ? result.Message : widgetMessage + Environment.NewLine + result.Message);
            });
        }

        private async void BtnClawTweaks_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy || !BtnClawTweaks.IsEnabled) return;
            bool restore = _clawTweaks == ClawTweaksState.Patched;
            if (!restore && !await ShowDialogAsync(Lang.S("ClawTweaksAdd"), Lang.S("ClawTweaksConfirm"),
                success: false, confirmation: true, acceptKey: "ClawTweaksApplyButton")) return;
            await RunDisplayOperationAsync(() => ClawTweaksResolutionPatch.Change(restore));
        }
        private async void BtnColorApply_Click(object sender, RoutedEventArgs e) =>
            await RunDisplayOperationAsync(DisplayEngine.ApplyColorProfile6500K);
        private async void BtnColorRestore_Click(object sender, RoutedEventArgs e) =>
            await RunDisplayOperationAsync(DisplayEngine.RestoreColorProfile);

        private Task RunDisplayOperationAsync(Func<(bool Ok, string Message)> operation) => RunBusyAsync(async () =>
        {
            var result = await Task.Run(operation);
            await RefreshDisplayStatusAsync();
            await ShowResultAsync(result);
        });

        // ---- TAB 0: Sleep & Power ----
        private async Task<bool> RefreshSleepStatusAsync()
        {
            _loading = true;
            try
            {
                var (cfg, snap, hibOn, hibMenu) = await Task.Run(() =>
                {
                    var cfg = SleepEngine.LoadConfig();
                    return (cfg, SleepEngine.Query(cfg), SleepEngine.IsHibernateEnabled(), SleepEngine.GetHibernateMenuState());
                });
                _sleepCfg = cfg;
                RenderSleepTelemetry(snap.LastSleep);
                UpdateHibernateControls(hibOn, hibMenu);
                await RefreshAdaptiveAsync(hibOn);
                if (!snap.Ok) return false;
                _sleepLive = snap.Live;
                _powerStatus = snap;
                _wakeItems = snap.WakeSources;

                SyncTimerButtons();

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

        private void UpdateHibernateControls(bool enabled, HibernateMenuState menu)
        {
            PnlEnableHibernate.Visibility = enabled && menu == HibernateMenuState.Shown
                ? Visibility.Collapsed : Visibility.Visible;
            TxtHibernateSetup.Text = Lang.S(!enabled ? "HibDisabledHint" :
                menu == HibernateMenuState.Blocked ? "HibernateMenuBlocked" : "HibernateMenuHint");
            BtnEnableHibernate.Content = Lang.S(enabled ? "ShowHibernateMenu" : "EnableHib");
            BtnEnableHibernate.Visibility = enabled && menu == HibernateMenuState.Blocked
                ? Visibility.Collapsed : Visibility.Visible;
            HibTimers.IsEnabled = enabled;
            BtnActHib.IsEnabled = enabled;
        }

        private void UpdateSleepTelemetryTimer()
        {
            if (!SleepPanel.IsVisible || WindowState == WindowState.Minimized)
            {
                _sleepTelemetryTimer.Stop();
                return;
            }

            _sleepTelemetryTimer.Start();
            RefreshSleepTelemetryIfVisible();
        }

        internal void RefreshSleepTelemetryIfVisible()
        {
            if (_sleepTelemetryTimer.IsEnabled && !IsBusy && !AppRef.ExitRequested)
                _ = RefreshSleepTelemetryAsync();
        }

        private async Task RefreshSleepTelemetryAsync()
        {
            if (_readingSleepTelemetry) return;
            _readingSleepTelemetry = true;
            try
            {
                var telemetry = await Task.Run(SleepEngine.QueryLastSleepTelemetry);
                if (_sleepTelemetryTimer.IsEnabled && !IsBusy && !AppRef.ExitRequested)
                    RenderSleepTelemetry(telemetry);
            }
            finally { _readingSleepTelemetry = false; }
        }

        private void RenderSleepTelemetry(SleepTelemetry telemetry)
        {
            _lastSleep = telemetry;
            BtnSleepStudy.IsEnabled = telemetry.Available;
            UpdateSleepHelp();
            if (telemetry.Available)
            {
                double elapsed = telemetry.UninterruptedSec;
                string duration = FormatDuration(Math.Max(1, (int)Math.Round(elapsed)));
                string hardware = Lang.S("PowerUnavailable");
                if (double.IsFinite(telemetry.HwDripsSec))
                {
                    int hardwareSeconds = (int)Math.Round(telemetry.HwDripsSec);
                    string hardwareDuration = hardwareSeconds == 0 ? (Lang.IsRu ? "0 с" : "0s")
                        : FormatDuration(hardwareSeconds);
                    hardware = $"{hardwareDuration} ({telemetry.HwDripsSec * 100.0 / elapsed:F1}%)";
                }
                TxtLastSleep.Text = Lang.IsRu
                    ? $"Последний сон: {duration} | аппаратный сон {hardware}"
                    : $"Last sleep: {duration} | hardware sleep {hardware}";
                if (telemetry.SessionCount > 1)
                    TxtLastSleep.Text += Lang.IsRu ? $" | сессий Windows: {telemetry.SessionCount}"
                        : $" | Windows sessions: {telemetry.SessionCount}";
                if (telemetry.HibernateAt is DateTime hibernateAt)
                {
                    string key = telemetry.HibernateReason switch
                    {
                        13 => "HibBudget", 6 => "HibTimerReason", 2 => "HibBattery", 4 => "HibApi",
                        0 => "HibButton", _ => "HibUnknown"
                    };
                    TxtLastSleep.Text += "\n" + Lang.F("HibTransition", hibernateAt, Lang.S(key));
                    if (telemetry.ResumedAt is DateTime resumed)
                        TxtLastSleep.Text += "\n" + Lang.F("HibDuration", FormatDuration(Math.Max(1,
                            (int)(resumed.ToUniversalTime() - hibernateAt.ToUniversalTime()).TotalSeconds)));
                    if (telemetry.StartCharge is double start && telemetry.EndCharge is double end)
                        TxtLastSleep.Text += "\n" + Lang.F("HibCharge", start, end);
                }
            }
            else TxtLastSleep.Text = Lang.S("NoSleepLog");

            var wakes = telemetry.UnwantedWakes24h;
            TxtLastSleepAlert.Visibility = wakes.Count > 0 || !telemetry.WakeHistoryReadable
                ? Visibility.Visible : Visibility.Collapsed;
            if (!telemetry.WakeHistoryReadable && wakes.Count == 0)
                TxtLastSleepAlert.Text = Lang.S("WakeHistoryUnavailable");
            else
            {
                var lines = wakes.Take(3).Select(w => $"{w.Timestamp:HH:mm} {w.Source} ({w.Kind})");
                TxtLastSleepAlert.Text = Lang.S("WakeHistory24h") + " " + string.Join("; ", lines);
                if (!telemetry.WakeHistoryReadable)
                    TxtLastSleepAlert.Text += " " + Lang.S("WakeHistoryUnavailable");
            }
        }

        private void UpdateSleepHelp()
        {
            SleepStatisticsHelp.Text = Lang.S("TipLastSleep");
            if (_lastSleep.Available)
                SleepStatisticsHelp.Text += "\n\n" + Lang.F("SleepDripsCount", _lastSleep.DripsTransitions);
        }

        private async void BtnSleepStudy_Click(object sender, RoutedEventArgs e)
        {
            if (_renderOnly || IsBusy || !_lastSleep.Available) return;
            SleepTelemetry telemetry = _lastSleep;
            var period = SleepStudyPeriod.FromTelemetry(telemetry);
            await RunBusyAsync(async () =>
            {
                var result = await Task.Run(() => SleepStudy.Analyze(period));
                string message = result.Status switch
                {
                    SleepStudyStatus.Complete => FormatSleepStudy(result.Summary!, telemetry),
                    SleepStudyStatus.NoDetails => FormatSleepStudy(new(period, [], null, null, false), telemetry),
                    SleepStudyStatus.Cancelled => Lang.S("SleepStudyCancelled"),
                    SleepStudyStatus.TimedOut => Lang.S("SleepStudyTimedOut"),
                    _ => Lang.S("SleepStudyFailed")
                };
                await ShowDialogAsync(Lang.S("SleepStudyTitle"), message, false, confirmation: false,
                    information: result.Status is SleepStudyStatus.Complete or SleepStudyStatus.NoDetails or SleepStudyStatus.Cancelled);
            });
        }

        private static string FormatSleepStudy(SleepStudySummary summary, SleepTelemetry telemetry)
        {
            var culture = Lang.Culture;
            var start = summary.Period.Start.ToLocalTime();
            var end = summary.Period.End.ToLocalTime();
            var lines = new List<string>
            {
                Lang.F("SleepStudyPeriod", start.ToString("g", culture),
                    end.Date == start.Date ? end.ToString("t", culture) : end.ToString("g", culture))
            };
            if (double.IsFinite(telemetry.HwDripsSec))
            {
                long outsideTicks = TimeSpan.FromSeconds(Math.Max(0, telemetry.UninterruptedSec - telemetry.HwDripsSec)).Ticks;
                lines.Add(Lang.F("SleepStudyOutside", FormatSleepActivityDuration(outsideTicks, culture)));
            }
            if (summary.DrainMwh is int mwh && summary.DrainPercent is double percent)
                lines.Add(Lang.F("SleepStudyBattery", percent.ToString("0.##", culture), mwh.ToString(culture)));
            lines.Add("");
            if (summary.Activity.Length == 0)
                lines.Add(Lang.S("SleepStudyNoDetails"));
            else
            {
                lines.Add(Lang.S("SleepStudyActive"));
                foreach (var item in summary.Activity)
                {
                    lines.Add(Lang.F("SleepStudyItem", SleepStudyName(item.Name), FormatSleepActivityDuration(item.Ticks, culture)));
                    if (item.DetailName != null && item.DetailTicks > 0)
                        lines.Add(Lang.F("SleepStudyDetail", SleepStudyName(item.DetailName),
                            FormatSleepActivityDuration(item.DetailTicks, culture)));
                }
            }
            if (summary.Partial) lines.Add("\n" + Lang.S("SleepStudyPartial"));
            return string.Join("\n", lines);
        }

        private static string FormatSleepActivityDuration(long ticks, CultureInfo culture)
        {
            double seconds = TimeSpan.FromTicks(ticks).TotalSeconds;
            if (seconds >= 60) return FormatDuration((int)Math.Round(seconds));
            if (seconds is > 0 and < 0.05) return Lang.S("LessThanTenthSecond");
            return seconds.ToString("0.#", culture) + (Lang.IsRu ? " с" : "s");
        }

        private static string SleepStudyName(string name)
        {
            if (name.Contains("NVM Express", StringComparison.OrdinalIgnoreCase)) return Lang.S("SleepStudyNvme");
            if (name.Contains("PCI Express Root", StringComparison.OrdinalIgnoreCase)) return Lang.S("SleepStudyPcie");
            if (name == "Low Power Phase") return Lang.S("SleepStudyPowerPhase");
            if (name.Contains("Integrated Sensor Solution", StringComparison.OrdinalIgnoreCase)) return Lang.S("SleepStudySensors");
            int acpiPath = name.IndexOf(@" (\_", StringComparison.Ordinal);
            return acpiPath >= 0 ? name[..acpiPath] : name;
        }

        private void SyncTimerButtons()
        {
            bool dc = PwrSrcDc.IsChecked == true;
            int slp = dc ? _sleepLive.DcSleepSec : _sleepLive.AcSleepSec;
            int hib = dc ? _sleepLive.DcHibSec : _sleepLive.AcHibSec;

            int button = dc ? _sleepLive.BatteryButtonAction ?? _sleepLive.ButtonAction : _sleepLive.ButtonAction;
            int? networkPolicy = dc ? _powerStatus.DcConnectivityPolicy : _powerStatus.AcConnectivityPolicy;
            int network = networkPolicy ?? (dc ? _sleepLive.BatteryConnectivity ?? _sleepLive.Connectivity : _sleepLive.Connectivity);
            int wakes = dc ? _sleepLive.BatteryRtcWake ?? _sleepLive.RtcWake : _sleepLive.RtcWake;
            int hybrid = dc ? _sleepLive.BatteryHybridSleep ?? _sleepLive.HybridSleep : _sleepLive.HybridSleep;
            BtnActSleep.IsChecked = button == 1;
            BtnActHib.IsChecked = button == 2;
            ChkStandbyNet.IsEnabled = _powerStatus.SupportsStandbyNetwork && networkPolicy == null;
            ChkStandbyNet.IsChecked = _powerStatus.SupportsStandbyNetwork ? network switch { 0 => false, 1 => true, _ => null } : false;
            ChkStandbyNet.ToolTip = !_powerStatus.SupportsStandbyNetwork ? Lang.S("PowerUnavailable")
                : networkPolicy != null ? Lang.S("WindowsPolicy") : network == 2 ? Lang.S("WindowsManaged") : null;
            ChkRtcWake.IsChecked = wakes switch { 0 => false, 1 => true, _ => null };
            ChkRtcWake.ToolTip = wakes == 2 ? Lang.S("ImportantTimers") : null;
            PnlHybridSleep.Visibility = _powerStatus.SupportsHybridSleep ? Visibility.Visible : Visibility.Collapsed;
            ChkHybridSleep.IsEnabled = _powerStatus.SupportsHybridSleep && BtnActHib.IsEnabled;
            ChkHybridSleep.IsChecked = ChkHybridSleep.IsEnabled && hybrid != 0;
            ChkHybridSleep.ToolTip = ChkHybridSleep.IsEnabled ? null : Lang.S("PowerUnavailable");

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

        private Task ApplySleepSettingsAsync(SleepSettings s) => RunBusyAsync(async () =>
        {
            var (ok, err) = await Task.Run(() => SleepEngine.Apply(s));
            if (!ok) await ShowResultAsync((false, err ?? "Error"));
            else
            {
                _sleepCfg.Settings = s.Clone();
                SleepEngine.SaveConfig(_sleepCfg);
            }
            await RefreshSleepStatusAsync();
        });

        private SleepEngine.AdaptiveValues? _adaptive;
        private int _percent, _hours;
        private int _adaptiveRevision;

        private async Task RefreshAdaptiveAsync(bool enabled)
        {
            int revision = ++_adaptiveRevision;
            try
            {
                var (live, backup) = await Task.Run(() =>
                {
                    var values = SleepEngine.ReadAdaptive();
                    return (values, SleepEngine.HasAdaptiveBackup(values.Scheme));
                });
                if (revision != _adaptiveRevision) return;
                if (_adaptive != live || !enabled)
                {
                    _adaptive = live;
                    _percent = live.Percent;
                    _hours = live.Seconds / 3600;
                    _customInterval = live.Seconds % 3600 != 0;
                }
                AdaptiveStatus.Visibility = Visibility.Collapsed;
                AdaptiveNumbers.IsEnabled = enabled;
                AdaptiveRestore.IsEnabled = enabled && backup;
                UpdateAdaptiveControls();
            }
            catch
            {
                if (revision != _adaptiveRevision) return;
                _adaptive = null;
                AdaptivePercent.Text = AdaptiveHours.Text = "—";
                AdaptiveStatus.Text = Lang.S("AdaptiveUnavailable");
                AdaptiveStatus.Visibility = Visibility.Visible;
                AdaptiveApply.IsEnabled = AdaptiveRestore.IsEnabled = AdaptiveNumbers.IsEnabled = false;
            }
        }

        private bool _customInterval;
        private void UpdateAdaptiveControls()
        {
            if (_adaptive == null) return;
            AdaptiveStatus.Text = Lang.S("AdaptiveRange");
            AdaptiveStatus.Visibility = _customInterval || _hours is < 1 or > 24 || _percent is < 1 or > 100
                ? Visibility.Visible : Visibility.Collapsed;
            AdaptivePercent.Text = _percent.ToString();
            AdaptiveHours.Text = _customInterval
                ? (_adaptive.Seconds / 3600.0).ToString("0.####", Lang.Culture) : _hours.ToString();
            AdaptiveApply.IsEnabled = AdaptiveNumbers.IsEnabled && !_customInterval &&
                _percent is >= 1 and <= 100 && _hours is >= 1 and <= 24 &&
                (_percent != _adaptive.Percent || _hours * 3600 != _adaptive.Seconds);
        }

        private void AdaptiveStep_Click(object sender, RoutedEventArgs e)
        {
            if (_adaptive == null || sender is not Button { Tag: string tag }) return;
            int step = tag.EndsWith(":-1") ? -1 : 1;
            if (tag.StartsWith("percent:")) _percent = Math.Clamp(_percent + step, 1, 100);
            else
            {
                _hours = Math.Clamp(_hours + (_customInterval && step < 0 ? 0 : step), 1, 24);
                _customInterval = false;
            }
            UpdateAdaptiveControls();
        }

        private async void AdaptiveApply_Click(object sender, RoutedEventArgs e) => await SetAdaptiveAsync(false);
        private async void AdaptiveRestore_Click(object sender, RoutedEventArgs e) => await SetAdaptiveAsync(true);

        private Task SetAdaptiveAsync(bool restore) => RunBusyAsync(async () =>
        {
            if (_adaptive is not { } expected) return;
            ++_adaptiveRevision;
            int percent = _percent, hours = _hours;
            var result = await Task.Run(() => SleepEngine.ChangeAdaptive(expected, percent, hours, restore));
            if (result.Ok) _adaptive = null;
            else await ShowResultAsync((false, result.Error ?? Lang.S("AdaptiveFailed")));
            await RefreshSleepStatusAsync();
        });

        private async void SleepTimer_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy || _loading || sender is not RadioButton rb || !int.TryParse(rb.Tag?.ToString(), out int sec)) return;
            if (PwrSrcDc.IsChecked == true) _sleepLive.DcSleepSec = sec; else _sleepLive.AcSleepSec = sec;
            await ApplySleepSettingsAsync(_sleepLive);
        }

        private async void HibTimer_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy || _loading || sender is not RadioButton rb || !int.TryParse(rb.Tag?.ToString(), out int sec)) return;
            if (PwrSrcDc.IsChecked == true) _sleepLive.DcHibSec = sec; else _sleepLive.AcHibSec = sec;
            await ApplySleepSettingsAsync(_sleepLive);
        }

        private async void BtnPowerAction_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy || _loading) return;
            int action = BtnActHib.IsChecked == true ? 2 : 1;
            if (PwrSrcDc.IsChecked == true) _sleepLive.BatteryButtonAction = action;
            else _sleepLive.ButtonAction = action;
            await ApplySleepSettingsAsync(_sleepLive);
        }

        private async void SleepFlag_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy || _loading) return;
            bool battery = PwrSrcDc.IsChecked == true;
            if (sender == ChkStandbyNet)
            {
                int value = ChkStandbyNet.IsChecked == true ? 1 : 0;
                if (battery) _sleepLive.BatteryConnectivity = value;
                else _sleepLive.Connectivity = value;
            }
            else if (sender == ChkRtcWake)
            {
                int value = ChkRtcWake.IsChecked == true ? 1 : 0;
                if (battery) _sleepLive.BatteryRtcWake = value;
                else _sleepLive.RtcWake = value;
            }
            else if (sender == ChkHybridSleep)
            {
                int value = ChkHybridSleep.IsChecked == true ? 1 : 0;
                if (battery) _sleepLive.BatteryHybridSleep = value;
                else _sleepLive.HybridSleep = value;
            }
            else return;
            await ApplySleepSettingsAsync(_sleepLive);
        }

        private async void ChkSleepCheckLogon_Click(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly || IsBusy) return;
            await RunBusyAsync(async () =>
            {
                Cfg.SleepCheckOnLogon = ChkSleepCheckLogon.IsChecked == true;
                if (Cfg.SleepCheckOnLogon) await EnsureAutostartEnabledAsync();
                Cfg.Save();
            });
        }

        private static string HibernateDiskSpace()
        {
            try
            {
                var drive = new DriveInfo(System.IO.Path.GetPathRoot(Environment.SystemDirectory)!);
                double gib = drive.AvailableFreeSpace / (1024d * 1024 * 1024);
                return Lang.F("HibernateDiskFree", drive.Name.TrimEnd('\\'), gib);
            }
            catch (IOException) { return Lang.S("HibernateDiskUnknown"); }
            catch (UnauthorizedAccessException) { return Lang.S("HibernateDiskUnknown"); }
        }

        private async void BtnEnableHibernate_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy || _loading) return;
            bool menuOnly = BtnActHib.IsEnabled;
            string message = menuOnly
                ? Lang.S("HibernateUseHint") + "\n\n" + Lang.S("HibernateMenuConfirm")
                : Lang.F("HibernateEnableConfirm", HibernateDiskSpace(), Lang.S("HibernateUseHint"));
            if (!await ShowDialogAsync(Lang.S(menuOnly ? "HibernateMenuTitle" : "HibernateEnableTitle"),
                message, success: false, confirmation: true,
                acceptKey: menuOnly ? "HibernateMenuAccept" : "EnableHib", information: true,
                messageMaxHeight: 320)) return;

            await RunBusyAsync(async () =>
            {
                var (ok, err) = await Task.Run(() => SleepEngine.SetUpHibernateElevated(menuOnly));
                if (!ok) await ShowResultAsync((false, err ?? "Error"));
                await RefreshSleepStatusAsync();
            });
        }

        private async void BtnWakeDisable_Click(object sender, RoutedEventArgs e) => await RunBusyAsync(async () =>
        {
            if (_wakeItems.Count == 0) return;
            var (ok, err, succeeded) = await Task.Run(() => SleepEngine.DisableWakeSourcesElevated(_wakeItems, _sleepCfg));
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
                await ShowResultAsync((false, err ?? "Error"));
            await RefreshSleepStatusAsync();
        });

        private async void BtnWakeRestore_Click(object sender, RoutedEventArgs e) => await RunBusyAsync(async () =>
        {
            if (_sleepCfg.DisabledWakeSources.Count == 0) return;
            var (ok, err, succeeded) = await Task.Run(() => SleepEngine.RestoreWakeSourcesElevated(_sleepCfg.DisabledWakeSources, _sleepCfg));
            if (succeeded.Count > 0)
            {
                _sleepCfg.DisabledWakeSources.RemoveAll(d => succeeded.Contains(d.Id));
                SleepEngine.SaveConfig(_sleepCfg);
            }
            if (!ok)
                await ShowResultAsync((false, err ?? "Error"));
            await RefreshSleepStatusAsync();
        });

        private async void BtnSleepRestore_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy || !await ShowDialogAsync(Lang.S("DialogResetTitle"), Lang.S("SleepResetConfirm"),
                success: false, confirmation: true)) return;

            await RunBusyAsync(async () =>
            {
                int? code = await Task.Run(() =>
                {
                    using var process = Process.Start(new ProcessStartInfo("powercfg.exe", "/restoredefaultschemes")
                    {
                        UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
                    });
                    if (process == null) return (int?)null;
                    process.WaitForExit();
                    return process.ExitCode;
                });
                if (code != 0)
                {
                    await ShowResultAsync((false, code is int error ? Lang.F("ExitCodeErr", error) : Lang.S("UacFail")));
                    return;
                }

                _adaptive = null;
                Cfg.SleepCheckOnLogon = false;
                _loading = true;
                ChkSleepCheckLogon.IsChecked = false;
                _loading = false;
                Cfg.Save();
                if (await RefreshSleepStatusAsync())
                {
                    _sleepCfg.Settings = _sleepLive.Clone();
                    SleepEngine.SaveConfig(_sleepCfg);
                }
            });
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
            a.ButtonsOnly = ChkAmbButtonsOnly.IsChecked == true;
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
            AmbButtonsOnlyRow.Visibility = isButtons ? Visibility.Visible : Visibility.Collapsed;
            ChkAmbButtonsOnly.IsChecked = a.ButtonsOnly;
            PickLeftCtrl.Caption = Lang.S("ColorLeftStick");
            PickRightCtrl.Caption = Lang.S(isButtons ? "ColorButtons" : "ColorRightStick");
            PickLeftCtrl.SetHex(a.StaticLeft ?? a.StaticColor);
            PickRightCtrl.SetHex(isButtons ? (a.ButtonsColor ?? a.StaticColor) : (a.StaticRight ?? a.StaticColor));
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
                EngineStatus.LedNotFound => Lang.S("AmbLedWriteFailed"),
                _ when eng.Settings.Mode == LightMode.Buttons => eng.Settings.ButtonsOnly
                    ? (Lang.IsRu ? "Работает: подсветка кнопок ABXY" : "Running: ABXY button lighting")
                    : (Lang.IsRu ? "Работает: статичная подсветка стиков и ABXY" : "Running: static stick and ABXY lighting"),
                _ when eng.Settings.Mode == LightMode.Static => Lang.IsRu ? "Работает: статический цвет" : "Running: static color",
                _ => Lang.IsRu ? "Работает: захват экрана и подсветка" : "Running: screen capture & lighting"
            };
        }

        // ---- TAB 3: Input & System ----
        private async void ChkInputOption_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly || IsBusy) return;
            await RunBusyAsync(async () =>
            {
                if (sender == ChkAutoRotate && ChkAutoRotate.IsChecked == true &&
                    !await Task.Run(() => InputEngine.IsAutoRotateProvisioned() || InputEngine.ProvisionAutoRotateElevated()))
                {
                    _loading = true;
                    ChkAutoRotate.IsChecked = false;
                    _loading = false;
                }
                SaveInputOptions();
            });
        }

        private void SaveInputOptions()
        {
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

        private async void BtnTestPulse_Click(object sender, RoutedEventArgs e)
        {
            if (AppRef.Input?.Pulse() == false)
                await ShowResultAsync((false, Lang.IsRu
                    ? "Windows не обнаружила доступный XInput-контроллер с вибрацией."
                    : "Windows did not find an available XInput controller with vibration."));
        }

        private void BtnOptimizeGitHub_Click(object sender, RoutedEventArgs e) =>
            Process.Start(new ProcessStartInfo("https://github.com/carbonumbrella/optimize-handheld/releases/latest") { UseShellExecute = true });

        private async void ChkAutostart_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly || IsBusy) return;
            bool on = ChkAutostart.IsChecked == true;
            await RunBusyAsync(async () =>
            {
                bool ok = await Task.Run(() => on
                    ? (!string.IsNullOrEmpty(Environment.ProcessPath) &&
                       LogonTask.Create(Environment.ProcessPath, "--tray", "ClawHub background utilities"))
                    : LogonTask.Delete());
                if (!ok)
                {
                    _loading = true;
                    ChkAutostart.IsChecked = !on;
                    _loading = false;
                    return;
                }
                Cfg.Autostart = on;
                Cfg.Save();
            });
        }

        private void ChkMinToTray_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || _renderOnly) return;
            Cfg.MinimizeToTray = ChkMinToTray.IsChecked == true;
            Cfg.Save();
        }

        private Task<bool> ShowResultAsync((bool Ok, string Message) result) =>
            ShowDialogAsync(Lang.S(result.Ok ? "DialogSuccess" : "DialogError"),
                result.Message, result.Ok, confirmation: false);

        internal void DismissDialogForExit() => _dialogResponse?.TrySetResult(false);

        private async Task<bool> ShowDialogAsync(string title, string message, bool success, bool confirmation,
            string? acceptKey = null, bool information = false, double messageMaxHeight = 200)
        {
            if (AppRef.ExitRequested) return false;
            var response = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var previousFocus = Keyboard.FocusedElement;
            bool restoreBusyOverlay = BusyOverlay.Visibility == Visibility.Visible;
            _dialogResponse = response;
            BusyOverlay.Visibility = Visibility.Collapsed;
            WindowContent.IsEnabled = false;
            DialogTitle.Text = title;
            DialogMessage.Text = message;
            DialogScroll.MaxHeight = messageMaxHeight;
            DialogGlyph.Text = information ? "i" : success ? "✓" : "!";
            string brush = information ? "Accent" : success ? "Ok" : "Danger";
            DialogGlyph.SetResourceReference(TextBlock.ForegroundProperty, brush);
            DialogIcon.SetResourceReference(Border.BorderBrushProperty, brush);
            DialogAccept.Content = Lang.S(acceptKey ?? (confirmation ? "DialogReset" : "DialogOk"));
            DialogCancel.Visibility = confirmation ? Visibility.Visible : Visibility.Collapsed;
            DialogOverlay.Visibility = Visibility.Visible;
            DialogScroll.ScrollToTop();
            (confirmation ? DialogCancel : DialogAccept).Focus();
            try
            {
                return await response.Task;
            }
            finally
            {
                DialogOverlay.Visibility = Visibility.Collapsed;
                _dialogResponse = null;
                WindowContent.IsEnabled = !_operationRunning;
                if (_operationRunning && restoreBusyOverlay)
                {
                    BusyOverlay.Visibility = Visibility.Visible;
                    BusyOverlay.Focus();
                }
                if (!_operationRunning)
                {
                    if (IsActive && previousFocus is UIElement { IsEnabled: true, IsVisible: true })
                        Keyboard.Focus(previousFocus);
                    AppRef.CompleteWindowOperation();
                }
            }
        }

        private void DialogAccept_Click(object sender, RoutedEventArgs e) => _dialogResponse?.TrySetResult(true);
        private void DialogCancel_Click(object sender, RoutedEventArgs e) => _dialogResponse?.TrySetResult(false);

        private void DialogOverlay_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            _dialogResponse?.TrySetResult(false);
        }
    }
}
