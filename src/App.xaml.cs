using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Application = System.Windows.Application;

namespace ClawHub
{
    public partial class App : Application
    {
        private const string MutexName = "Local\\ClawHub_Singleton";
        private const string ShowEventName = "Local\\ClawHub_Show";
        private const string QuitEventName = "Local\\ClawHub_Quit";

        private const int WM_POWERBROADCAST = 0x0218;
        private const int PBT_APMRESUMEAUTOMATIC = 0x0012;
        private const int PBT_POWERSETTINGCHANGE = 0x8013;
        private static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

        [StructLayout(LayoutKind.Sequential)]
        private struct POWERBROADCAST_SETTING { public Guid PowerSetting; public uint DataLength; public byte Data; }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid PowerSettingGuid, uint Flags);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterPowerSettingNotification(IntPtr Handle);

        private Mutex? _mutex;
        private bool _ownsMutex;
        private EventWaitHandle? _showEvent, _quitEvent;
        private RegisteredWaitHandle? _showWait, _quitWait;
        private NotifyIcon? _tray;
        private ToolStripMenuItem? _miSettings, _miExit;
        private MainWindow? _win;
        private FileSystemWatcher? _cfgWatcher;
        private HwndSource? _powerHwnd;
        private IntPtr _powerNotify;
        private long _ignoreWatcherUntilTick;
        private bool _exiting, _showingWindow, _exitPending, _reloadPending;
        internal bool ExitRequested => _exitPending || _exiting;
        internal Task LogonChecks { get; private set; } = Task.CompletedTask;

        public HubSettings Config { get; private set; } = null!;
        public AmbilightEngine? Ambilight { get; private set; }
        public InputEngine? Input { get; private set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            if (e.Args is ["--patch-clawtweaks-resolutions"] or ["--restore-clawtweaks-resolutions"])
            {
                Shutdown(ClawTweaksResolutionPatch.RunElevated(e.Args[0] == "--restore-clawtweaks-resolutions"));
                return;
            }

            if (e.Args is ["--install-color-profile"] or ["--uninstall-color-profile"])
            {
                try { Shutdown(DisplayEngine.RegisterColorProfileElevated(e.Args[0] == "--install-color-profile")); }
                catch (Exception ex) { Shutdown(ex is UnauthorizedAccessException ? 5 : 1); }
                return;
            }

            if (e.Args is ["--enable-hibernate"] or ["--show-hibernate-menu"])
            {
                Shutdown(SleepEngine.RunHibernateSetup(menuOnly: e.Args[0] == "--show-hibernate-menu"));
                return;
            }

            if (e.Args.Length >= 2 && e.Args[0] == "--render")
            {
                Config = new HubSettings();
                ApplyTheme(Config.ThemeMode);
                Lang.Apply(Resources, Config.Language);
                RenderAllTabs(e.Args[1]);
                Shutdown(0);
                return;
            }

            int ai = Array.IndexOf(e.Args, "--set-autostart");
            if (ai >= 0 && ai + 1 < e.Args.Length)
            {
                bool on = e.Args[ai + 1].Equals("on", StringComparison.OrdinalIgnoreCase);
                bool ok = on
                    ? (!string.IsNullOrEmpty(Environment.ProcessPath) && LogonTask.Create(Environment.ProcessPath, "--tray", "ClawHub background utilities"))
                    : LogonTask.Delete();
                if (ok)
                {
                    var cfg = HubSettings.LoadForStartup();
                    cfg.Autostart = on;
                    cfg.Save();
                }
                Shutdown(ok ? 0 : 1);
                return;
            }

            bool quit = Array.Exists(e.Args, a => a.Equals("--quit", StringComparison.OrdinalIgnoreCase));
            bool startInTray = Array.Exists(e.Args, a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));

            // Publish the command events before taking the singleton mutex so early launches can signal them.
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            _quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
            _mutex = new Mutex(false, MutexName);
            try { _ownsMutex = _mutex.WaitOne(0); }
            catch (AbandonedMutexException) { _ownsMutex = true; }

            if (!_ownsMutex)
            {
                if (quit)
                {
                    _quitEvent.Set();
                    try { _ownsMutex = _mutex.WaitOne(5000); }
                    catch (AbandonedMutexException) { _ownsMutex = true; }
                }
                else if (!startInTray)
                {
                    _showEvent.Set();
                }
                Shutdown(quit && !_ownsMutex ? 1 : 0);
                return;
            }

            if (quit)
            {
                Shutdown(0);
                return;
            }

            _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, -1, false);
            _quitWait = ThreadPool.RegisterWaitForSingleObject(_quitEvent, (_, _) => Dispatcher.BeginInvoke(ExitApp), null, -1, false);

            HubSettings.Saved += () => Interlocked.Exchange(ref _ignoreWatcherUntilTick, Environment.TickCount64 + 800);
            Config = HubSettings.LoadForStartup();
            SleepStudy.CleanupAbandonedReports();
            ApplyTheme(Config.ThemeMode);
            Lang.Apply(Resources, Config.Language);

            Ambilight = new AmbilightEngine(Config.Ambilight.Clone(), run: true);
            Input = new InputEngine(Config);

            if (startInTray)
                LogonChecks = RunLogonChecksAsync();

            SetupTray();
            SetupPowerListener();
            StartConfigWatcher();

            if (!startInTray)
                ShowWindow();
        }

        public void ApplyTheme(ThemePreference pref)
        {
            bool? forceLight = pref switch
            {
                ThemePreference.Light => true,
                ThemePreference.Dark => false,
                _ => null
            };
            Theme.Apply(Resources, forceLight);
        }

        public void RefreshLanguage()
        {
            Lang.Apply(Resources, Config.Language);
            if (_miSettings != null) _miSettings.Text = Lang.S("TraySettings");
            if (_miExit != null) _miExit.Text = Lang.S("TrayExit");
            _win?.RefreshAllTexts();
        }

        private Task RunLogonChecksAsync() => Task.Run(() =>
            {
                try
                {
                    if (Config.VrrCheckOnLogon)
                    {
                        var snap = ArcSyncEngine.Query();
                        var expected = Config.ExpectedVrrMode;
                        var (curHz, maxHz, lowerHz, has60) = DisplayEngine.GetRefreshRates();
                        uint targetHz = Config.GetExpectedRefreshRate(maxHz, lowerHz, has60);
                        bool lfcMismatch = expected != VrrMode.Off && !snap.MatchesLfc(Config.VrrExpectedLfc);
                        if (snap.DetectedMode != expected || lfcMismatch || curHz != targetHz)
                        {
                            var result = ArcSyncEngine.Apply(expected, Config.VrrExpectedLfc, targetHz);
                            if (!result.Ok) ArcSyncEngine.Log(result.Message);
                        }
                    }
                }
                catch { }

                try
                {
                    if (Config.SleepCheckOnLogon)
                    {
                        var sleepCfg = SleepEngine.LoadConfig();
                        var snap = SleepEngine.Query(sleepCfg);
                        if (snap.Ok && !snap.Live.Matches(sleepCfg.Settings))
                            SleepEngine.Apply(sleepCfg.Settings);
                    }
                }
                catch { }
            });

        private void SetupTray()
        {
            Icon? icon = null;
            try { icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? ""); } catch { }
            icon ??= SystemIcons.Application;

            var menu = new ContextMenuStrip();
            _miSettings = new ToolStripMenuItem(Lang.S("TraySettings"), null, (_, _) => ShowWindow());
            _miExit = new ToolStripMenuItem(Lang.S("TrayExit"), null, (_, _) => ExitApp());
            menu.Items.Add(_miSettings);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_miExit);

            _tray = new NotifyIcon
            {
                Icon = icon,
                Text = "ClawHub",
                Visible = true,
                ContextMenuStrip = menu
            };
            _tray.MouseClick += (_, args) => { if (args.Button == MouseButtons.Left) ShowWindow(); };
        }

        public void ShowWindow()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(ShowWindow);
                return;
            }

            if (_exiting || _exitPending || _showingWindow) return;
            _showingWindow = true;
            try
            {
                if (_win == null)
                {
                    _win = new MainWindow();
                    MainWindow = _win;
                }
                if (!_win.IsVisible) _win.Show();
                if (_win.WindowState == WindowState.Minimized) _win.WindowState = WindowState.Normal;
                _win.Activate();
            }
            finally { _showingWindow = false; }
        }

        public void HandleWindowClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (_exiting) return;
            if (_win?.IsBusy == true)
            {
                e.Cancel = true;
                return;
            }
            if (Config.MinimizeToTray)
            {
                e.Cancel = true;
                _win?.Hide();
                return;
            }
            ExitApp();
        }

        private void SetupPowerListener()
        {
            try
            {
                var p = new HwndSourceParameters("ClawHubPower")
                {
                    Width = 0,
                    Height = 0,
                    WindowStyle = 0
                };
                _powerHwnd = new HwndSource(p);
                _powerHwnd.AddHook(PowerWndProc);
                Guid g = GUID_CONSOLE_DISPLAY_STATE;
                _powerNotify = RegisterPowerSettingNotification(_powerHwnd.Handle, ref g, 0);
            }
            catch { }
        }

        private IntPtr PowerWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_POWERBROADCAST)
            {
                int powerEvent = wParam.ToInt32();
                if (powerEvent == PBT_APMRESUMEAUTOMATIC)
                    _win?.RefreshSleepTelemetryIfVisible();
                else if (powerEvent == PBT_POWERSETTINGCHANGE && lParam != IntPtr.Zero)
                {
                    var ps = Marshal.PtrToStructure<POWERBROADCAST_SETTING>(lParam);
                    if (ps.PowerSetting == GUID_CONSOLE_DISPLAY_STATE && ps.DataLength >= 1)
                    {
                        if (Ambilight != null) Ambilight.DisplayOff = ps.Data == 0;
                        if (ps.Data == 1) _win?.RefreshSleepTelemetryIfVisible();
                    }
                }
            }
            return IntPtr.Zero;
        }

        private void StartConfigWatcher()
        {
            try
            {
                Directory.CreateDirectory(HubSettings.Dir);
                _cfgWatcher = new FileSystemWatcher(HubSettings.Dir, "settings.json")
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName,
                    EnableRaisingEvents = true
                };
                void OnChange(object _, FileSystemEventArgs __)
                {
                    if (Environment.TickCount64 < Interlocked.Read(ref _ignoreWatcherUntilTick)) return;
                    Interlocked.Exchange(ref _ignoreWatcherUntilTick, Environment.TickCount64 + 400);
                    Dispatcher.BeginInvoke(ReloadConfig);
                }
                _cfgWatcher.Changed += OnChange;
                _cfgWatcher.Renamed += OnChange;
            }
            catch { }
        }

        private void ReloadConfig()
        {
            if (_exiting || _exitPending) return;
            if (_win?.IsBusy == true)
            {
                _reloadPending = true;
                return;
            }

            try
            {
                Config = HubSettings.Load();
                if (Ambilight != null) Ambilight.Settings = Config.Ambilight.Clone();
                if (Input != null) Input.UpdateSettings(Config);
                ApplyTheme(Config.ThemeMode);
                _win?.ReloadFromExternalConfig();
                RefreshLanguage();
            }
            catch { }
        }

        internal void CompleteWindowOperation()
        {
            if (_exitPending) ExitApp();
            else if (_reloadPending)
            {
                _reloadPending = false;
                ReloadConfig();
            }
        }

        public void ExitApp()
        {
            if (_exiting) return;
            _exitPending = true;
            _win?.DismissDialogForExit();
            if (_win?.IsBusy == true) return;

            _exiting = true;
            try { _showWait?.Unregister(null); } catch { }
            try { _quitWait?.Unregister(null); } catch { }
            try { _cfgWatcher?.Dispose(); } catch { }
            if (_powerNotify != IntPtr.Zero) { try { UnregisterPowerSettingNotification(_powerNotify); } catch { } _powerNotify = IntPtr.Zero; }
            try { _powerHwnd?.Dispose(); } catch { }
            try { Ambilight?.Dispose(); } catch { }
            try { Input?.Dispose(); } catch { }
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
            Shutdown(0);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { base.OnExit(e); }
            finally
            {
                _showEvent?.Dispose();
                _quitEvent?.Dispose();
                if (_ownsMutex) _mutex?.ReleaseMutex();
                _mutex?.Dispose();
            }
        }

        private static void RenderAllTabs(string outDir)
        {
            Directory.CreateDirectory(outDir);
            var win = new MainWindow(renderOnly: true);
            var root = (FrameworkElement)win.Content;
            win.Content = null;

            var holder = new Border { Child = root, Width = 860, MaxHeight = 760 };
            holder.SetResourceReference(Border.BackgroundProperty, "Bg");
            holder.SetResourceReference(TextElement.ForegroundProperty, "Fg");
            holder.SetValue(TextElement.FontFamilyProperty, new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"));
            holder.SetValue(TextElement.FontSizeProperty, 13.0);

            for (int i = 0; i < win.TabCount; i++)
            {
                win.SelectTab(i);
                holder.Measure(new System.Windows.Size(860, 760));
                holder.UpdateLayout();
                holder.Measure(new System.Windows.Size(860, 760));
                double desiredH = Math.Min(760, Math.Ceiling(holder.DesiredSize.Height));
                holder.Arrange(new Rect(0, 0, 860, desiredH));
                holder.UpdateLayout();

                int w = (int)Math.Ceiling(860 * 1.5);
                int h = (int)Math.Ceiling(desiredH * 1.5);
                var rtb = new RenderTargetBitmap(w, h, 144, 144, PixelFormats.Pbgra32);
                rtb.Render(holder);
                var enc = new JpegBitmapEncoder { QualityLevel = 92 };
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using var fs = File.Create(Path.Combine(outDir, $"tab{i}.jpg"));
                enc.Save(fs);
            }
        }
    }
}
