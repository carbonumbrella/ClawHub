using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Windows.Forms;

namespace ClawHub
{
    internal sealed class IdleHibernation : IDisposable
    {
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
        private readonly Func<bool> _isBusy;
        private readonly InputEngine.GamepadActivity _gamepad = new();
        private readonly uint _sessionId;
        private int _acSeconds, _batterySeconds;
        private long _activityFloor;
        private long _retryAfter;
        private int _revision;
        private PowerLineStatus _source = PowerLineStatus.Unknown;
        private bool _checking;

        internal IdleHibernation(Func<bool> isBusy)
        {
            _isBusy = isBusy;
            using var current = Process.GetCurrentProcess();
            _sessionId = (uint)current.SessionId;
            _timer.Tick += CheckIdle;
        }

        internal static int ValidDelay(int seconds) => seconds is 300 or 600 or 1800 or 3600 or 7200 ? seconds : 0;

        internal void SetDelays(int acSeconds, int batterySeconds)
        {
            if (_acSeconds == acSeconds && _batterySeconds == batterySeconds) return;
            _acSeconds = acSeconds;
            _batterySeconds = batterySeconds;
            ResetActivity();
            if (acSeconds == 0 && batterySeconds == 0) _timer.Stop();
            else _timer.Start();
        }

        internal void ResetActivity()
        {
            _activityFloor = Environment.TickCount64;
            _retryAfter = 0;
            ++_revision;
        }

        internal static bool IsIdle(int seconds, long elapsedSinceReset, uint windowsIdle) =>
            seconds > 0 && elapsedSinceReset >= seconds * 1000L && windowsIdle >= seconds * 1000L;

        private bool IsIdleNow(int seconds)
        {
            long now = Environment.TickCount64;
            if (_gamepad.Read()) _activityFloor = now;
            var input = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
            if (!GetLastInputInfo(ref input)) return false;
            uint windowsIdle = unchecked((uint)now - input.Tick);
            // Non-monotonic input timestamps ahead of this sample must not trigger hibernation.
            return windowsIdle <= int.MaxValue && IsIdle(seconds, now - _activityFloor, windowsIdle);
        }

        private async void CheckIdle(object? sender, EventArgs e)
        {
            if (_checking || _isBusy()) return;
            if (WTSGetActiveConsoleSessionId() != _sessionId)
            {
                _activityFloor = Environment.TickCount64;
                return;
            }
            var power = SystemInformation.PowerStatus.PowerLineStatus;
            if (power != _source)
            {
                _source = power;
                ResetActivity();
            }
            if (power == PowerLineStatus.Unknown) return;
            bool battery = power == PowerLineStatus.Offline;
            int delay = battery ? _batterySeconds : _acSeconds;
            if (delay == 0 || !IsIdleNow(delay) || Environment.TickCount64 < _retryAfter) return;

            _checking = true;
            int revision = _revision;
            try
            {
                var plan = await Task.Run(SleepEngine.ReadHibernateTimers);
                if (revision != _revision || _isBusy() || WTSGetActiveConsoleSessionId() != _sessionId ||
                    power != SystemInformation.PowerStatus.PowerLineStatus ||
                    !IsIdleNow(delay)) return;
                if (!plan.CanHibernateWhileIdle(battery))
                {
                    _retryAfter = Environment.TickCount64 + 60000;
                    return;
                }
                // A plan or a user's activity may have changed while we read the settings.
                if (WindowsPowerScheme.Active() != Guid.Parse(plan.Scheme)) return;
                WriteLog($"Idle hibernation requested after {delay} seconds ({(battery ? "battery" : "AC")}).");
                using var shutdown = Process.Start(new ProcessStartInfo(
                    Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/h")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                }) ?? throw new InvalidOperationException("Could not start the Windows hibernation command.");
                ResetActivity();
                await shutdown.WaitForExitAsync();
                if (shutdown.ExitCode != 0)
                    WriteLog($"Idle hibernation rejected by shutdown.exe ({shutdown.ExitCode}).");
            }
            catch (Exception ex)
            {
                _retryAfter = Environment.TickCount64 + 60000;
                WriteLog($"Idle hibernation: {ex.Message}");
            }
            finally { _checking = false; }
        }

        public void Dispose()
        {
            ++_revision;
            _timer.Stop();
            _timer.Tick -= CheckIdle;
        }

        private static void WriteLog(string message)
        {
            try
            {
                Directory.CreateDirectory(HubSettings.Dir);
                File.AppendAllText(Path.Combine(HubSettings.Dir, "idle-hibernation.log"),
                    $"{DateTimeOffset.Now:o} {message}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LastInput
        {
            internal uint Size;
            internal uint Tick;
        }

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LastInput input);
        [DllImport("kernel32.dll")]
        private static extern uint WTSGetActiveConsoleSessionId();
    }
}
