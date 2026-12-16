using System;
using System.Diagnostics;
using System.Management;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ClawHub
{
    public enum EngineStatus
    {
        None,
        Off,
        PausedLocked,
        PausedScreenOff,
        OffOnBattery,
        EcoOnBattery,
        CaptureUnavailable,
        LedNotFound
    }

    /// <summary>Background loop: capture -> colors -> smoothing -> HID. Applies the battery policy,
    /// pauses on lock / display off, follows the display backlight when asked.</summary>
    public sealed class AmbilightEngine : IDisposable
    {
        public volatile AmbilightSettings Settings;
        public readonly float[] Current = new float[27];   // smoothed LED colors (for the UI preview)
        public volatile EngineStatus Status = EngineStatus.None;
        private volatile bool _displayOff;
        public bool DisplayOff
        {
            get => _displayOff;
            set
            {
                if (_displayOff == value) return;
                _displayOff = value;
                _wake.Set();
            }
        }

        readonly HidLeds _leds = new();
        readonly Thread _thread;
        readonly ManualResetEventSlim _stop = new(false);
        readonly AutoResetEvent _wake = new(false);
        readonly SessionSwitchEventHandler _sessionSwitch;
        volatile bool _run = true, _locked, _started;
        int _displayBrightness = 100;
        long _brightnessCheckedAt;

        public AmbilightEngine(AmbilightSettings s, bool run = true)
        {
            Settings = s;
            _thread = new Thread(Loop) { IsBackground = true, Name = "ambilight", Priority = ThreadPriority.BelowNormal };
            _sessionSwitch = (_, e) =>
                _locked = e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect
                    || (_locked && e.Reason is not (SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect));
            if (!run) { _run = false; return; }  // --render: settings holder only, no capture, no LEDs
            _started = true;
            SystemEvents.SessionSwitch += _sessionSwitch;
            _thread.Start();
        }

        public static bool OnBattery => SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline;

        int DisplayBrightness()
        {
            long now = Environment.TickCount64;
            if (now - _brightnessCheckedAt < 1000) return _displayBrightness;  // WMI at most once a second
            _brightnessCheckedAt = now;
            try
            {
                using var q = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
                foreach (ManagementObject o in q.Get()) { _displayBrightness = Convert.ToInt32(o["CurrentBrightness"]); break; }
            }
            catch { }
            return _displayBrightness;
        }

        void Loop()
        {
            using var cap = new Capture();
            float[]? targets = null;
            byte[]? lastSent = null; int lastBright = -1;
            bool dark = false, captureOpen = false;
            LightMode? lastMode = null;
            var sw = Stopwatch.StartNew();
            var idleSignals = new WaitHandle[] { _stop.WaitHandle, _wake };
            try
            {
                while (_run)
                {
                    var s = Settings;
                    bool battery = OnBattery;
                    bool screenPaused = DisplayOff;
                    bool active = s.Enabled && !_locked && !screenPaused && !(battery && s.OnBattery == BatteryPolicy.Off);
                    if (!active)
                    {
                        if (captureOpen)
                        {
                            cap.Dispose();
                            captureOpen = false;
                            targets = null;
                        }
                        if (!dark)
                        {
                            _leds.Off();
                            _leds.Dispose();
                            dark = true;
                            lastSent = null;
                            Array.Clear(Current);
                        }
                        Status = !s.Enabled ? EngineStatus.Off
                            : _locked ? EngineStatus.PausedLocked
                            : screenPaused ? EngineStatus.PausedScreenOff
                            : EngineStatus.OffOnBattery;
                        WaitHandle.WaitAny(idleSignals, screenPaused ? Timeout.Infinite : 300);
                        continue;
                    }
                    dark = false;
                    if (lastMode != s.Mode)
                    {
                        lastMode = s.Mode;
                        targets = null;
                    }
                    bool staticMode = s.Mode is LightMode.Static or LightMode.Buttons;
                    bool buttonsOnly = s.Mode == LightMode.Buttons && s.ButtonsOnly;
                    int modeFps = staticMode ? 20 : Math.Clamp(s.Fps, 5, 60);
                    int fps = battery && s.OnBattery == BatteryPolicy.Eco ? Math.Min(modeFps, 10) : modeFps;
                    long frameStart = sw.ElapsedTicks;
                    long frameTicks = (Stopwatch.Frequency + fps - 1) / fps;
                    EngineStatus readyStatus = EngineStatus.None;

                    if (staticMode)
                    {
                        if (captureOpen)
                        {
                            cap.Dispose();
                            captureOpen = false;
                        }
                        targets = StaticTargets(s);
                        if (buttonsOnly) Array.Clear(Current, 0, 24);
                    }
                    else
                    {
                        try
                        {
                            captureOpen = true;
                            float[]? grid = cap.Next(Math.Max(5, 1000 / fps));
                            if (grid != null) targets = ColorEngine.Targets(grid, cap.Width, cap.Height, s.Mode, s.Saturation, ScreenArea.Crop());
                            if (battery && s.OnBattery == BatteryPolicy.Eco) readyStatus = EngineStatus.EcoOnBattery;
                        }
                        catch (Exception e)
                        {
                            Status = EngineStatus.CaptureUnavailable;
                            AmbilightLog.Write("capture: " + e.Message);
                            WaitHandle.WaitAny(idleSignals, 1000);
                            continue;
                        }
                    }
                    if (!_run) break;
                    if (targets == null)
                    {
                        Status = readyStatus;
                        WaitForFrame(sw, frameStart, frameTicks);
                        continue;
                    }

                    // Smoothing with deadband (from the Python version): move toward the target only when the
                    // change is visible, snap tiny tails so values settle and USB writes stop.
                    float maxDiff = 0;
                    for (int i = 0; i < 27; i++) maxDiff = Math.Max(maxDiff, Math.Abs(targets[i] - Current[i]));
                    float k = s.Mode is LightMode.Static or LightMode.Buttons ? 0.25f : (float)s.Smoothness;
                    for (int i = 0; i < 27; i++)
                    {
                        float d = targets[i] - Current[i];
                        if (maxDiff >= 3f) Current[i] += d * k;
                        else if (Math.Abs(d) < 0.5f) Current[i] = targets[i];
                    }

                    int bright = s.BrightnessSource == BrightnessSource.Display ? DisplayBrightness() * s.Brightness / 100 : s.Brightness;
                    var bytes = new byte[27];
                    for (int i = 0; i < 27; i++) bytes[i] = (byte)Math.Clamp((int)Current[i], 0, 255);
                    if (s.Mode is LightMode.Ambient or LightMode.Vibrant) AbxyCurve(bytes);  // the scene's light on the button color
                    bright = AbxyBrightness(bytes, bright, buttonsOnly);  // the screen's brightness, every mode
                    if (lastSent == null || bright != lastBright || !bytes.AsSpan().SequenceEqual(lastSent))
                    {
                        if (!_leds.Write(bytes, bright))
                        {
                            Status = EngineStatus.LedNotFound;
                            AmbilightLog.Write("HID write failed");
                            lastSent = null;
                            _stop.Wait(1000);
                            continue;
                        }
                        if (lastSent == null) AmbilightLog.Write($"LEDs updated (brightness {bright}%)");
                        lastSent = bytes; lastBright = bright;
                    }

                    Status = readyStatus;
                    WaitForFrame(sw, frameStart, frameTicks);
                }
            }
            finally
            {
                try { if (!dark) _leds.Off(); } catch { }
                try { _leds.Dispose(); } catch { }
            }
        }

        private void WaitForFrame(Stopwatch clock, long start, long frameTicks)
        {
            long remaining = frameTicks - (clock.ElapsedTicks - start);
            if (remaining > 0)
                _stop.Wait((int)Math.Ceiling(1000.0 * remaining / Stopwatch.Frequency));
        }

        // The ABXY LED is dimmer than the stick rings (tuned by eye on the Claw 8 AI+, 2026-11-06). Its light follows a
        // curve, buttons = light^ABXY_GAMMA (0..1): a weak light gains most (4% -> 20%, x5), the gain fades toward the
        // top (50% -> 71%, 100% stays 100%). In the screen modes the curve lifts the color (the hue stays; below
        // ABXY_BLACK it stays dark, so the buttons still go out). In "Один цвет" / "Кнопки" the color is the user's own
        // and already full, so the curve lifts the brightness instead (AbxyBrightness).
        const double ABXY_GAMMA = 0.5;
        const double ABXY_BLACK = 0.02;
        // the curve on the shared brightness, every mode (a dim screen: 10% -> 35%, 30% -> 58%, 50% -> 73%): 0.5 still
        // sank at a dim screen, 0.1 was far too bright, 0.4 lit the buttons a touch early (by eye on the Claw)
        const double ABXY_BRIGHT_GAMMA = 0.45;

        static void AbxyCurve(byte[] rgb)
        {
            double r = rgb[24], g = rgb[25], b = rgb[26], v = Math.Max(r, Math.Max(g, b)) / 255.0;
            if (v < ABXY_BLACK) return;
            double scale = Math.Pow(v, ABXY_GAMMA) / v;
            rgb[24] = (byte)Math.Clamp((int)Math.Round(r * scale), 0, 255);
            rgb[25] = (byte)Math.Clamp((int)Math.Round(g * scale), 0, 255);
            rgb[26] = (byte)Math.Clamp((int)Math.Round(b * scale), 0, 255);
        }

        /// <summary>"Один цвет" / "Кнопки": the buttons get brightness^ABXY_GAMMA (screen at 30% -> 55%). The controller has
        /// one brightness for all LEDs, so it is set for the buttons, and the stick colors are dimmed back by the same
        /// factor: the sticks keep the plain brightness. Returns the brightness to send.</summary>
        static int AbxyBrightness(byte[] rgb, int bright, bool buttonsOnly)
        {
            if (bright <= 0) return bright;
            double x = bright / 100.0, lifted = Math.Pow(x, ABXY_BRIGHT_GAMMA);
            if (!buttonsOnly)  // sticks back to their own level: x of the full scale, sent at "lifted"
                for (int i = 0; i < 24; i++) rgb[i] = (byte)Math.Clamp((int)Math.Round(rgb[i] * x / lifted), 0, 255);
            return (int)Math.Round(lifted * 100);
        }

        // The helper's LED order is right stick, left stick, then ABXY.
        private static float[] StaticTargets(AmbilightSettings settings)
        {
            bool buttonsMode = settings.Mode == LightMode.Buttons;
            bool buttonsOnly = buttonsMode && settings.ButtonsOnly;
            var left = buttonsOnly ? System.Drawing.Color.Black : ParseColor(settings.StaticLeft ?? settings.StaticColor);
            var right = buttonsOnly ? System.Drawing.Color.Black : ParseColor(settings.StaticRight ?? settings.StaticColor);
            var buttons = buttonsMode ? ParseColor(settings.ButtonsColor ?? settings.StaticColor) : right;
            var colors = new float[27];
            for (int i = 0; i < 9; i++)
            {
                var color = i < 4 ? right : i < 8 ? left : buttons;
                colors[i * 3] = color.R;
                colors[i * 3 + 1] = color.G;
                colors[i * 3 + 2] = color.B;
            }
            return colors;
        }

        private static System.Drawing.Color ParseColor(string color)
        {
            try { return System.Drawing.ColorTranslator.FromHtml(color); }
            catch (Exception ex) when (ex is ArgumentException or FormatException) { return System.Drawing.Color.Black; }
        }

        public void Dispose()
        {
            SystemEvents.SessionSwitch -= _sessionSwitch;
            _run = false;
            _stop.Set();
            if (_started)
            {
                if (_thread.IsAlive) _thread.Join(2500);
            }
            else
            {
                _leds.Dispose();
            }
        }
    }
}
