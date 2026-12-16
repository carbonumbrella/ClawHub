using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Windows.Devices.Sensors;

namespace ClawHub
{
    static class InputLog
    {
        static readonly object Gate = new();
        public static void Write(string msg)
        {
            try
            {
                lock (Gate)
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClawHub");
                    Directory.CreateDirectory(dir);
                    string path = Path.Combine(dir, "input.log");
                    if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024) File.Delete(path);
                    File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff}  {msg}\n");
                }
            }
            catch { }
        }
    }

    public sealed class InputEngine : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104, WM_KEYUP = 0x0101, WM_SYSKEYUP = 0x0105;
        private const uint LLKHF_INJECTED = 0x10;
        private const uint WM_TIMER = 0x0113;
        private const int HookRefreshMs = 30000;
        private const long StalePulseMs = 60;

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public UIntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int pt_x, pt_y; }
        [StructLayout(LayoutKind.Sequential)] private struct XINPUT_VIBRATION { public ushort wLeftMotorSpeed, wRightMotorSpeed; }
        [StructLayout(LayoutKind.Sequential)] private struct XINPUT_GAMEPAD { public ushort wButtons; public byte bLeftTrigger, bRightTrigger; public short sThumbLX, sThumbLY, sThumbRX, sThumbRY; }
        [StructLayout(LayoutKind.Sequential)] private struct XINPUT_STATE { public uint dwPacketNumber; public XINPUT_GAMEPAD Gamepad; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public uint dmFields;
            public int dmPositionX, dmPositionY;
            public uint dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GetModuleHandle(string? lpModuleName);
        [DllImport("user32.dll")] private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG lpMsg);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG lpMsg);
        [DllImport("user32.dll", SetLastError = true)] private static extern UIntPtr SetTimer(IntPtr window, UIntPtr id, uint interval, IntPtr callback);
        [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr window, UIntPtr id);
        [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? lpszClass, string? lpszWindow);
        [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int EnumDisplaySettings(string? dev, int mode, ref DEVMODE dm);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsEx(string? dev, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr lp);
        [DllImport("xinput1_4.dll")] private static extern uint XInputSetState(uint dwUserIndex, ref XINPUT_VIBRATION pVibration);
        [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint dwUserIndex, out XINPUT_STATE pState);
        [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint uPeriod);
        [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint uPeriod);

        [ComImport, Guid("D5120AA3-46BA-44C5-822D-CA8092C1FC72")] private class FrameworkInputPane { }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("5752238B-24F0-495A-82F1-2FD593056796")]
        private interface IFrameworkInputPane
        {
            void Advise([MarshalAs(UnmanagedType.IUnknown)] object pHandler, out uint pdwCookie);
            void AdviseWithHWND(IntPtr hwnd, [MarshalAs(UnmanagedType.IUnknown)] object pHandler, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void Location(out RECT prcInputPaneScreenLocation);
        }

        private const int ENUM_CURRENT_SETTINGS = -1;
        private const uint DM_PELSWIDTH = 0x80000, DM_PELSHEIGHT = 0x100000, DM_DISPLAYORIENTATION = 0x80;
        private const uint CDS_UPDATEREGISTRY = 0x01;
        private const uint DMDO_90 = 1, DMDO_270 = 3;
        private const ushort XINPUT_DPAD_UP = 0x0001, XINPUT_DPAD_DOWN = 0x0002, XINPUT_DPAD_LEFT = 0x0004, XINPUT_DPAD_RIGHT = 0x0008;
        private const ushort DpadMask = XINPUT_DPAD_UP | XINPUT_DPAD_DOWN | XINPUT_DPAD_LEFT | XINPUT_DPAD_RIGHT;
        private const ushort XINPUT_A = 0x1000, XINPUT_B = 0x2000, XINPUT_X = 0x4000, XINPUT_Y = 0x8000;
        private const byte VK_BACK = 0x08, VK_RETURN = 0x0D, VK_MENU = 0x12, VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28, VK_APPS = 0x5D;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint WM_QUIT = 0x0012;

        private static readonly int[] RotateMap = [0, 3, 2, 1];
        private readonly object _motorLock = new();
        private readonly AutoResetEvent _pulseSignal = new(false);
        private readonly BlockingCollection<long> _work = new(32);
        private readonly HashSet<uint> _down = new();
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private volatile bool _run = true;
        private volatile bool _haptics;
        private volatile bool _explorerNav;
        private volatile bool _desktopNav;
        private volatile bool _autoRotate;
        private volatile int _strength = 1; // 0=soft(20), 1=medium(35), 2=strong(60)
        private long _motorDeadline;
        private uint? _motorController;
        private long _visTick = -100000;
        private bool _visCached;
        private IFrameworkInputPane? _fip;
        private HookProc? _proc;
        private IntPtr _hook;
        private long _lastHookActivity;
        private uint _hookThreadId;

        private readonly Thread _motorThread, _workThread, _pollThread, _rotateThread, _hookThread;

        public InputEngine(HubSettings s)
        {
            UpdateSettings(s);
            InputLog.Write($"InputEngine ctor: haptics={_haptics}, strength={_strength}");
            try { timeBeginPeriod(1); } catch { }

            _motorThread = new Thread(MotorLoop) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            _workThread = new Thread(WorkLoop) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            _workThread.SetApartmentState(ApartmentState.STA);
            _pollThread = new Thread(PollLoop) { IsBackground = true };
            _rotateThread = new Thread(RotateLoop) { IsBackground = true };
            _hookThread = new Thread(HookLoop) { IsBackground = true, Priority = ThreadPriority.AboveNormal };

            _motorThread.Start();
            _workThread.Start();
            _pollThread.Start();
            _rotateThread.Start();
            _hookThread.Start();
        }

        public void UpdateSettings(HubSettings s)
        {
            _haptics = s.HapticsEnabled;
            _strength = Math.Clamp(s.HapticStrength, 0, 2);
            _explorerNav = s.ExplorerNavEnabled;
            _desktopNav = s.DesktopNavEnabled;
            _autoRotate = s.AutoRotateEnabled;
        }

        public bool Pulse()
        {
            lock (_motorLock)
            {
                if (!_run || !_haptics) return false;
                int pct = _strength switch { 0 => 20, 2 => 60, _ => 35 };
                ushort speed = (ushort)(pct * 65535 / 100);
                if (_motorController is uint active && SetMotors(active, speed, speed))
                {
                    _motorDeadline = _clock.ElapsedMilliseconds + 25;
                    _pulseSignal.Set();
                    return true;
                }

                _motorController = null;
                _motorDeadline = 0;
                for (uint index = 0; index < 4; index++)
                {
                    if (XInputGetState(index, out _) != 0 || !SetMotors(index, speed, speed)) continue;
                    _motorController = index;
                    _motorDeadline = _clock.ElapsedMilliseconds + 25;
                    _pulseSignal.Set();
                    return true;
                }
                return false;
            }
        }

        private static bool SetMotors(uint index, ushort left, ushort right)
        {
            var vibration = new XINPUT_VIBRATION { wLeftMotorSpeed = left, wRightMotorSpeed = right };
            return XInputSetState(index, ref vibration) == 0;
        }

        internal static bool TryReadGamepadButtons(uint index, out GamepadButtons buttons)
        {
            uint status = XInputGetState(index, out var state);
            buttons = status == 0 ? (GamepadButtons)state.Gamepad.wButtons : GamepadButtons.None;
            return status == 0;
        }

        internal sealed class GamepadActivity
        {
            private readonly XINPUT_STATE?[] _previous = new XINPUT_STATE?[4];

            internal bool Read()
            {
                bool active = false;
                for (uint index = 0; index < _previous.Length; index++)
                {
                    if (XInputGetState(index, out var state) != 0)
                    {
                        _previous[index] = null;
                        continue;
                    }
                    var previous = _previous[index];
                    _previous[index] = state;
                    var pad = state.Gamepad;
                    bool controlsInUse = pad.wButtons != 0 || pad.bLeftTrigger > 30 || pad.bRightTrigger > 30 ||
                        Math.Abs((int)pad.sThumbLX) > 7849 || Math.Abs((int)pad.sThumbLY) > 7849 ||
                        Math.Abs((int)pad.sThumbRX) > 8689 || Math.Abs((int)pad.sThumbRY) > 8689;
                    // An unchanged neutral sample with a new packet can be a press and
                    // release between polls. Ignore sub-dead-zone analog drift.
                    bool shortPress = previous is { } last && last.dwPacketNumber != state.dwPacketNumber &&
                        pad.sThumbLX == last.Gamepad.sThumbLX && pad.sThumbLY == last.Gamepad.sThumbLY &&
                        pad.sThumbRX == last.Gamepad.sThumbRX && pad.sThumbRY == last.Gamepad.sThumbRY &&
                        pad.bLeftTrigger == last.Gamepad.bLeftTrigger && pad.bRightTrigger == last.Gamepad.bRightTrigger;
                    active |= controlsInUse || shortPress;
                }
                return active;
            }
        }

        private void StopMotors()
        {
            if (_motorController is uint index) SetMotors(index, 0, 0);
            _motorController = null;
            _motorDeadline = 0;
        }

        private void HookLoop()
        {
            _hookThreadId = GetCurrentThreadId();
            _proc = HookCallback;
            RefreshHook();
            UIntPtr timer = SetTimer(IntPtr.Zero, UIntPtr.Zero, HookRefreshMs, IntPtr.Zero);
            try
            {
                while (_run && GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
                {
                    if (msg.message == WM_TIMER && msg.hwnd == IntPtr.Zero && msg.wParam.ToInt64() == (long)timer.ToUInt64())
                    {
                        if (_clock.ElapsedMilliseconds - _lastHookActivity >= HookRefreshMs) RefreshHook();
                        continue;
                    }
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
            }
            finally
            {
                if (timer != UIntPtr.Zero) KillTimer(IntPtr.Zero, timer);
                if (_hook != IntPtr.Zero) { UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
            }
        }

        private void RefreshHook()
        {
            if (_proc == null) return;
            IntPtr next = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            if (next == IntPtr.Zero)
            {
                InputLog.Write($"SetWindowsHookEx: {Marshal.GetLastWin32Error()}");
                return;
            }
            if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
            _hook = next;
            _down.Clear();
            _lastHookActivity = _clock.ElapsedMilliseconds;
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                _lastHookActivity = _clock.ElapsedMilliseconds;
                int m = wParam.ToInt32();
                try
                {
                    var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    if (k.dwExtraInfo == ClawHubExtraInfo)
                        return CallNextHookEx(_hook, nCode, wParam, lParam);
                    if (m == WM_KEYDOWN || m == WM_SYSKEYDOWN)
                    {
                        bool injected = (k.flags & LLKHF_INJECTED) != 0;
                        if (_haptics && injected && _down.Add(k.vkCode))
                            _work.TryAdd(_clock.ElapsedMilliseconds, 0);
                    }
                    else if (m == WM_KEYUP || m == WM_SYSKEYUP)
                    {
                        _down.Remove(k.vkCode);
                    }
                }
                catch { }
            }
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        private void MotorLoop()
        {
            while (_run)
            {
                int delay = Timeout.Infinite;
                lock (_motorLock)
                {
                    if (_motorDeadline != 0)
                    {
                        long rem = _motorDeadline - _clock.ElapsedMilliseconds;
                        if (rem <= 0) StopMotors();
                        else delay = (int)rem;
                    }
                }
                _pulseSignal.WaitOne(delay);
            }
        }

        private void WorkLoop()
        {
            foreach (long t0 in _work.GetConsumingEnumerable())
            {
                if (!_run) break;
                if (_clock.ElapsedMilliseconds - t0 > StalePulseMs) continue;
                if (_haptics && KeyboardVisibleCached() && _clock.ElapsedMilliseconds - t0 <= StalePulseMs)
                    Pulse();
            }
        }

        private bool KeyboardVisibleCached()
        {
            long now = _clock.ElapsedMilliseconds;
            if (now - _visTick > 100)
            {
                try
                {
                    _fip ??= (IFrameworkInputPane)new FrameworkInputPane();
                    _fip.Location(out RECT r);
                    _visCached = !(r.left == 0 && r.top == 0 && r.right == 0 && r.bottom == 0);
                    _visTick = _clock.ElapsedMilliseconds;
                }
                catch (Exception ex)
                {
                    InputLog.Write($"Keyboard visibility: {ex.Message}");
                    _fip = null;
                    _visCached = false;
                    _visTick = _clock.ElapsedMilliseconds + 900;
                }
            }
            return _visCached;
        }

        private enum NavTarget { None, Explorer, Desktop }

        private void PollLoop()
        {
            const long FocusGraceMs = 250;
            const long DpadInitialDelayMs = 380;
            const long DpadRepeatMs = 65;
            ushort prev = 0;
            ushort dpadDir = 0;
            long dpadNextRepeat = 0;
            IntPtr lastHwnd = IntPtr.Zero;
            long enteredAt = 0;
            var sb = new StringBuilder(64);
            while (_run)
            {
                int sleepMs = 80;
                try
                {
                    var (fg, target) = (_explorerNav || _desktopNav) ? GetForegroundNavTarget(sb) : (IntPtr.Zero, NavTarget.None);
                    bool enabled = (target == NavTarget.Explorer && _explorerNav) || (target == NavTarget.Desktop && _desktopNav);
                    if (enabled && fg != IntPtr.Zero && XInputGetState(0, out XINPUT_STATE st) == 0)
                    {
                        sleepMs = 20;
                        ushort now = st.Gamepad.wButtons;
                        long tick = _clock.ElapsedMilliseconds;
                        if (fg != lastHwnd) { lastHwnd = fg; enteredAt = tick; prev = now; dpadDir = 0; dpadNextRepeat = 0; }
                        else if (tick - enteredAt < FocusGraceMs) { prev = now; dpadDir = 0; dpadNextRepeat = 0; }
                        else
                        {
                            ushort pressed = (ushort)(now & ~prev);
                            bool isDesktop = target == NavTarget.Desktop;
                            if ((pressed & XINPUT_A) != 0) { Tap(VK_RETURN); if (_haptics) Pulse(); }
                            if ((pressed & XINPUT_Y) != 0) { TapWith(VK_MENU, VK_UP); if (_haptics && !isDesktop) Pulse(); }
                            if ((pressed & XINPUT_B) != 0) { Tap(VK_BACK); if (_haptics && !isDesktop) Pulse(); }
                            if ((pressed & XINPUT_X) != 0) { Tap(VK_APPS); if (_haptics && !isDesktop) Pulse(); }
                            if (isDesktop)
                            {
                                ushort dpadNow = (ushort)(now & DpadMask);
                                if (dpadNow == 0)
                                {
                                    dpadDir = 0;
                                    dpadNextRepeat = 0;
                                }
                                else if (dpadNow != dpadDir)
                                {
                                    TapDpad(dpadNow);
                                    dpadDir = dpadNow;
                                    dpadNextRepeat = tick + DpadInitialDelayMs;
                                }
                                else if (tick >= dpadNextRepeat)
                                {
                                    TapDpad(dpadNow);
                                    dpadNextRepeat = tick + DpadRepeatMs;
                                }
                            }
                            else
                            {
                                dpadDir = 0;
                                dpadNextRepeat = 0;
                            }
                            prev = now;
                        }
                    }
                    else { lastHwnd = IntPtr.Zero; prev = 0; dpadDir = 0; dpadNextRepeat = 0; }
                }
                catch { }
                Thread.Sleep(sleepMs);
            }
        }

        private static void TapDpad(ushort mask)
        {
            if ((mask & XINPUT_DPAD_UP) != 0) Tap(VK_UP);
            if ((mask & XINPUT_DPAD_DOWN) != 0) Tap(VK_DOWN);
            if ((mask & XINPUT_DPAD_LEFT) != 0) Tap(VK_LEFT);
            if ((mask & XINPUT_DPAD_RIGHT) != 0) Tap(VK_RIGHT);
        }

        private static (IntPtr hwnd, NavTarget target) GetForegroundNavTarget(StringBuilder sb)
        {
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return (IntPtr.Zero, NavTarget.None);
            sb.Length = 0;
            GetClassName(h, sb, sb.Capacity);
            string cls = sb.ToString();
            if (cls == "CabinetWClass") return (h, NavTarget.Explorer);
            if (cls == "Progman") return (h, NavTarget.Desktop);
            if (cls == "WorkerW" && FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                return (h, NavTarget.Desktop);
            return (IntPtr.Zero, NavTarget.None);
        }

        private void RotateLoop()
        {
            SimpleOrientationSensor? sensor = null;
            int candidate = -1, stable = 0, lastApplied = -1;
            while (_run)
            {
                try
                {
                    if (!_autoRotate) { Thread.Sleep(600); continue; }
                    if (!IsAutoRotateProvisioned() || !IsRotationUnlocked()) { Thread.Sleep(700); lastApplied = -1; continue; }
                    sensor ??= SimpleOrientationSensor.GetDefault();
                    if (sensor == null) { Thread.Sleep(1000); continue; }
                    int ori = (int)sensor.GetCurrentOrientation();
                    if (ori >= 4) { Thread.Sleep(400); continue; }
                    int target = RotateMap[ori & 3] & 3;
                    if (target == candidate) { if (stable < 2) stable++; }
                    else { candidate = target; stable = 1; }
                    if (stable >= 2 && target != lastApplied && SetDisplayOrientation((uint)target))
                        lastApplied = target;
                }
                catch { sensor = null; }
                Thread.Sleep(400);
            }
        }

        public static bool IsAutoRotateProvisioned()
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AutoRotation");
                return k != null && Convert.ToInt32(k.GetValue("SlateEnable") ?? 0) != 0 && Convert.ToInt32(k.GetValue("SensorPresent") ?? 0) != 0;
            }
            catch { return false; }
        }

        public static bool ProvisionAutoRotateElevated()
        {
            try
            {
                const string key = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AutoRotation";
                string cmd = $"/c reg add \"{key}\" /v SlateEnable /t REG_DWORD /d 1 /f && reg add \"{key}\" /v SensorPresent /t REG_DWORD /d 1 /f";
                using var p = Process.Start(new ProcessStartInfo("cmd.exe", cmd)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                if (p == null || !p.WaitForExit(15000)) return false;
                return p.ExitCode == 0 && IsAutoRotateProvisioned();
            }
            catch { return false; }
        }

        public static bool IsRotationUnlocked()
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AutoRotation");
                object? v = k?.GetValue("Enable");
                return v == null || Convert.ToInt32(v) != 0;
            }
            catch { return true; }
        }

        private static bool SetDisplayOrientation(uint dmdo)
        {
            string? dev = null;
            try { dev = Screen.PrimaryScreen?.DeviceName; } catch { }
            var dm = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
            if (EnumDisplaySettings(dev, ENUM_CURRENT_SETTINGS, ref dm) == 0 || dm.dmPelsWidth == 0) return false;
            if (dm.dmDisplayOrientation == dmdo) return true;
            uint lw = dm.dmPelsWidth, lh = dm.dmPelsHeight;
            if (dm.dmDisplayOrientation == DMDO_90 || dm.dmDisplayOrientation == DMDO_270) (lw, lh) = (lh, lw);
            bool portrait = dmdo == DMDO_90 || dmdo == DMDO_270;
            dm.dmPelsWidth = portrait ? lh : lw;
            dm.dmPelsHeight = portrait ? lw : lh;
            dm.dmDisplayOrientation = dmdo;
            dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYORIENTATION;
            return ChangeDisplaySettingsEx(dev, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero) == 0;
        }

        private static readonly UIntPtr ClawHubExtraInfo = new(0x434C4157);

        private static void Tap(byte vk)
        {
            keybd_event(vk, 0, 0, ClawHubExtraInfo);
            keybd_event(vk, 0, KEYEVENTF_KEYUP, ClawHubExtraInfo);
        }

        private static void TapWith(byte mod, byte vk)
        {
            keybd_event(mod, 0, 0, ClawHubExtraInfo);
            keybd_event(vk, 0, 0, ClawHubExtraInfo);
            keybd_event(vk, 0, KEYEVENTF_KEYUP, ClawHubExtraInfo);
            keybd_event(mod, 0, KEYEVENTF_KEYUP, ClawHubExtraInfo);
        }

        public void Dispose()
        {
            _run = false;
            _work.CompleteAdding();
            _pulseSignal.Set();
            if (_hookThreadId != 0) PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            try { _hookThread.Join(300); } catch { }
            try { _workThread.Join(200); } catch { }
            try { _motorThread.Join(200); } catch { }
            try { timeEndPeriod(1); } catch { }
            lock (_motorLock) StopMotors();
        }
    }
}
