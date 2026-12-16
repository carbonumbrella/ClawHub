using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Json;
using System.Threading;

namespace ClawHub
{
    public enum VrrMode
    {
        Full = 2,   // EXCELLENT
        Stock = 4,  // COMPATIBLE
        Off = 5     // OFF
    }

    public sealed class ArcSyncConfig
    {
        public VrrMode Mode { get; set; } = VrrMode.Full;
        public bool LfcEnabled { get; set; } = true;
        public string Language { get; set; } = "auto";
    }

    public sealed class DriverSnapshot
    {
        public bool ControlLibOk { get; set; }
        public float MonMinHz { get; set; }
        public float MonMaxHz { get; set; }
        public int ProfileId { get; set; }
        public string ProfileName { get; set; } = "";
        public float ActiveMinHz { get; set; }
        public float ActiveMaxHz { get; set; }
        public uint IncUs { get; set; }
        public uint DecUs { get; set; }

        public bool D3dOk { get; set; }
        public bool LowFpsEnabled { get; set; }
        public bool HighFpsEnabled { get; set; }
        public string Error { get; set; } = "";

        public bool LfcEnabled => LowFpsEnabled && HighFpsEnabled;
        public bool MatchesLfc(bool enabled) => D3dOk && LowFpsEnabled == enabled && HighFpsEnabled == enabled;
        public VrrMode? DetectedMode => ProfileId switch
        {
            2 => VrrMode.Full,
            4 => VrrMode.Stock,
            5 => VrrMode.Off,
            _ => null
        };
    }

    static class ArcSyncEngine
    {
        private const int CustomProfile = 7;

        public static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ArcSyncSwitch");
        public static readonly string ConfigPath = Path.Combine(DataDir, "config.json");
        public static readonly string LogPath = Path.Combine(DataDir, "apply.log");

        public static ArcSyncConfig LoadConfig()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    using var fs = File.OpenRead(ConfigPath);
                    var ser = new DataContractJsonSerializer(typeof(ArcSyncConfig));
                    return (ser.ReadObject(fs) as ArcSyncConfig) ?? new ArcSyncConfig();
                }
            }
            catch { }
            return new ArcSyncConfig();
        }

        public static void SaveConfig(ArcSyncConfig cfg)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                using var fs = File.Create(ConfigPath);
                new DataContractJsonSerializer(typeof(ArcSyncConfig)).WriteObject(fs, cfg);
            }
            catch { }
        }

        public static void Log(string msg)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}");
            }
            catch { }
        }

        public static DriverSnapshot Query()
        {
            var snap = new DriverSnapshot();
            try
            {
                QueryControlLib(snap);
            }
            catch (Exception ex)
            {
                snap.Error = ex.Message;
            }

            try
            {
                var lfc = DirectVrrEscape.Invoke(0);
                if (lfc.NtStatus == 0)
                {
                    snap.D3dOk = true;
                    snap.LowFpsEnabled = lfc.LowFpsSolutionEnabled;
                    snap.HighFpsEnabled = lfc.HighFpsSolutionEnabled;
                }
                else if (string.IsNullOrEmpty(snap.Error))
                {
                    snap.Error = $"D3DKMT 0x{lfc.NtStatus:X8}";
                }
            }
            catch (Exception ex)
            {
                if (string.IsNullOrEmpty(snap.Error)) snap.Error = ex.Message;
            }
            return snap;
        }

        private static readonly object ApplyLock = new();

        public static (bool Ok, string Message) Apply(VrrMode mode, bool lfcEnabled, uint targetHz)
        {
            lock (ApplyLock)
            {
                var before = Query();
                uint previousHz = DisplayEngine.GetCurrentRefreshHz();
                if (!before.ControlLibOk || before.ProfileId is < 1 or > CustomProfile ||
                    (mode != VrrMode.Off && !before.D3dOk) || previousHz == 0 || targetHz == 0)
                    return (false, string.IsNullOrWhiteSpace(before.Error)
                        ? "Cannot read the current VRR, LFC or refresh-rate settings." : before.Error);

                string error = "";
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        SetProfile(mode);
                        if (mode != VrrMode.Off) SetLfc(lfcEnabled, lfcEnabled);
                        if (DisplayEngine.GetCurrentRefreshHz() != targetHz && !DisplayEngine.SetRefreshHz(targetHz))
                            throw new InvalidOperationException($"Windows could not set {targetHz} Hz.");

                        Thread.Sleep(250);
                        var current = Query();
                        if (current.ControlLibOk && current.DetectedMode == mode &&
                            (mode == VrrMode.Off || current.MatchesLfc(lfcEnabled)) &&
                            DisplayEngine.GetCurrentRefreshHz() == targetHz)
                            return (true, "");
                        error = string.IsNullOrWhiteSpace(current.Error) ?
                            "Windows or the driver did not confirm the requested VRR, LFC and refresh rate." : current.Error;
                    }
                    catch (Exception ex) { error = ex.Message; }
                    if (attempt < 2) Thread.Sleep(600);
                }

                var rollbackErrors = new List<string>();
                void TryRestore(Action restore)
                {
                    try { restore(); }
                    catch (Exception ex) { rollbackErrors.Add(ex.Message); }
                }

                if (DisplayEngine.GetCurrentRefreshHz() != previousHz)
                    TryRestore(() =>
                    {
                        if (!DisplayEngine.SetRefreshHz(previousHz))
                            throw new InvalidOperationException($"Could not restore {previousHz} Hz.");
                    });
                TryRestore(() => RestoreProfile(before));
                if (before.D3dOk && mode != VrrMode.Off)
                    TryRestore(() => SetLfc(before.LowFpsEnabled, before.HighFpsEnabled));
                var restored = Query();
                if (!restored.ControlLibOk || restored.ProfileId != before.ProfileId ||
                    (before.ProfileId == CustomProfile &&
                        (restored.ActiveMinHz != before.ActiveMinHz || restored.ActiveMaxHz != before.ActiveMaxHz ||
                         restored.IncUs != before.IncUs || restored.DecUs != before.DecUs)) ||
                    (before.D3dOk && mode != VrrMode.Off && (!restored.D3dOk ||
                        restored.LowFpsEnabled != before.LowFpsEnabled || restored.HighFpsEnabled != before.HighFpsEnabled)) ||
                    DisplayEngine.GetCurrentRefreshHz() != previousHz)
                    rollbackErrors.Add("The original settings could not be verified.");
                if (rollbackErrors.Count != 0) error += " Rollback: " + string.Join(" ", rollbackErrors);
                return (false, error);
            }
        }

        private static void SetProfile(VrrMode mode)
        {
            SetProfile(new ArcSyncProfileParams { Profile = (int)mode });
        }

        private static void RestoreProfile(DriverSnapshot before)
        {
            var profile = new ArcSyncProfileParams { Profile = before.ProfileId };
            if (before.ProfileId == CustomProfile)
            {
                profile.MinRefreshRateInHz = before.ActiveMinHz;
                profile.MaxRefreshRateInHz = before.ActiveMaxHz;
                profile.MaxFrameTimeIncreaseInUs = before.IncUs;
                profile.MaxFrameTimeDecreaseInUs = before.DecUs;
            }
            SetProfile(profile);
        }

        private static void SetProfile(ArcSyncProfileParams profile)
        {
            profile.Size = (uint)Marshal.SizeOf<ArcSyncProfileParams>();
            int status = 0;
            WithPrimaryArcSyncDisplay(disp => status = ctlSetIntelArcSyncProfile(disp, ref profile));
            if (status != 0) throw new InvalidOperationException($"ControlLib 0x{(uint)status:X8}");
        }

        private static void SetLfc(bool low, bool high)
        {
            var first = DirectVrrEscape.Invoke(low ? 3u : 4u);
            var second = DirectVrrEscape.Invoke(high ? 5u : 6u);
            if (first.NtStatus != 0 || second.NtStatus != 0)
                throw new InvalidOperationException($"D3DKMT 0x{first.NtStatus:X8}/0x{second.NtStatus:X8}");
        }

        // ---- ControlLib.dll P/Invoke ----
        [StructLayout(LayoutKind.Sequential)]
        struct CtlApplicationId
        {
            public uint Data1;
            public ushort Data2;
            public ushort Data3;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] Data4;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct CtlInitArgs
        {
            public uint Size;
            public byte Version;
            public uint AppVersion;
            public uint Flags;
            public uint SupportedVersion;
            public CtlApplicationId ApplicationUid;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ArcSyncMonitorParams
        {
            public uint Size;
            public byte Version;
            [MarshalAs(UnmanagedType.U1)] public bool IsSupported;
            public float MinimumRefreshRateInHz;
            public float MaximumRefreshRateInHz;
            public uint MaxFrameTimeIncreaseInUs;
            public uint MaxFrameTimeDecreaseInUs;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ArcSyncProfileParams
        {
            public uint Size;
            public byte Version;
            public int Profile;
            public float MaxRefreshRateInHz;
            public float MinRefreshRateInHz;
            public uint MaxFrameTimeIncreaseInUs;
            public uint MaxFrameTimeDecreaseInUs;
        }

        [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int ctlInit(ref CtlInitArgs args, out IntPtr api);
        [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int ctlClose(IntPtr api);
        [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int ctlEnumerateDevices(IntPtr api, ref uint count, IntPtr devices);
        [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int ctlEnumerateDisplayOutputs(IntPtr adapter, ref uint count, IntPtr displays);
        [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int ctlGetIntelArcSyncInfoForMonitor(IntPtr display, ref ArcSyncMonitorParams p);
        [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int ctlGetIntelArcSyncProfile(IntPtr display, ref ArcSyncProfileParams p);
        [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int ctlSetIntelArcSyncProfile(IntPtr display, ref ArcSyncProfileParams p);

        static string GetProfileName(int profile)
        {
            string[] names = { "INVALID", "RECOMMENDED", "EXCELLENT", "GOOD", "COMPATIBLE", "OFF", "VESA", "CUSTOM" };
            return profile >= 0 && profile < names.Length ? names[profile] : profile.ToString();
        }

        static CtlInitArgs NewInitArgs() => new()
        {
            Size = (uint)Marshal.SizeOf<CtlInitArgs>(),
            Version = 0,
            AppVersion = 0x00010001,
            ApplicationUid = new CtlApplicationId { Data4 = new byte[8] }
        };

        static void WithPrimaryArcSyncDisplay(Action<IntPtr> action)
        {
            var init = NewInitArgs();
            int r = ctlInit(ref init, out IntPtr api);
            if (r != 0) throw new InvalidOperationException($"ControlLib init: 0x{(uint)r:X8}");

            IntPtr adapters = IntPtr.Zero;
            try
            {
                uint ac = 0;
                r = ctlEnumerateDevices(api, ref ac, IntPtr.Zero);
                if (r != 0 || ac == 0) throw new InvalidOperationException(Lang.S("ErrNoAdapter"));
                adapters = Marshal.AllocHGlobal((int)ac * IntPtr.Size);
                ctlEnumerateDevices(api, ref ac, adapters);

                for (int a = 0; a < ac; a++)
                {
                    IntPtr adp = Marshal.ReadIntPtr(adapters, a * IntPtr.Size);
                    uint dc = 0;
                    if (ctlEnumerateDisplayOutputs(adp, ref dc, IntPtr.Zero) != 0 || dc == 0) continue;
                    IntPtr displays = Marshal.AllocHGlobal((int)dc * IntPtr.Size);
                    try
                    {
                        if (ctlEnumerateDisplayOutputs(adp, ref dc, displays) != 0) continue;
                        for (int d = 0; d < dc; d++)
                        {
                            IntPtr disp = Marshal.ReadIntPtr(displays, d * IntPtr.Size);
                            var m = new ArcSyncMonitorParams { Size = (uint)Marshal.SizeOf<ArcSyncMonitorParams>() };
                            if (ctlGetIntelArcSyncInfoForMonitor(disp, ref m) == 0 && m.IsSupported)
                            {
                                action(disp);
                                return;
                            }
                        }
                    }
                    finally { Marshal.FreeHGlobal(displays); }
                }
                throw new InvalidOperationException(Lang.S("ErrNoArcDisplay"));
            }
            finally
            {
                if (adapters != IntPtr.Zero) Marshal.FreeHGlobal(adapters);
                ctlClose(api);
            }
        }

        static void QueryControlLib(DriverSnapshot snap)
        {
            WithPrimaryArcSyncDisplay(disp =>
            {
                var m = new ArcSyncMonitorParams { Size = (uint)Marshal.SizeOf<ArcSyncMonitorParams>() };
                int mr = ctlGetIntelArcSyncInfoForMonitor(disp, ref m);
                var p = new ArcSyncProfileParams { Size = (uint)Marshal.SizeOf<ArcSyncProfileParams>() };
                int pr = ctlGetIntelArcSyncProfile(disp, ref p);
                if (mr != 0 || pr != 0) throw new InvalidOperationException($"ControlLib query: 0x{(uint)mr:X8}/0x{(uint)pr:X8}");

                snap.ControlLibOk = true;
                snap.MonMinHz = m.MinimumRefreshRateInHz;
                snap.MonMaxHz = m.MaximumRefreshRateInHz;
                snap.ProfileId = p.Profile;
                snap.ProfileName = GetProfileName(p.Profile);
                snap.ActiveMinHz = p.MinRefreshRateInHz;
                snap.ActiveMaxHz = p.MaxRefreshRateInHz;
                snap.IncUs = p.MaxFrameTimeIncreaseInUs;
                snap.DecUs = p.MaxFrameTimeDecreaseInUs;
            });
        }

        // ---- Direct Intel D3DKMT VRR/LFC escape ----
        sealed class VrrState
        {
            public uint NtStatus;
            public bool Supported;
            public bool Enabled;
            public bool HighFpsSolutionEnabled;
            public bool LowFpsSolutionEnabled;
        }

        static class DirectVrrEscape
        {
            const int DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x1;
            const uint D3DKMT_ESCAPE_DRIVERPRIVATE = 0;
            const int PrivateDataSize = 124;
            const int HeaderSize = 16;
            const uint DisplayEscapeMajor = 1;
            const uint VrrEscapeMinor = 10;

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            struct DISPLAY_DEVICE
            {
                public int cb;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
                public int StateFlags;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
            }

            [StructLayout(LayoutKind.Sequential)]
            struct LUID { public uint LowPart; public int HighPart; }

            [StructLayout(LayoutKind.Sequential)]
            struct D3DKMT_OPENADAPTERFROMHDC
            {
                public IntPtr hDc;
                public uint hAdapter;
                public LUID AdapterLuid;
                public uint VidPnSourceId;
            }

            [StructLayout(LayoutKind.Sequential)]
            struct D3DKMT_CLOSEADAPTER { public uint hAdapter; }

            [StructLayout(LayoutKind.Sequential)]
            struct D3DKMT_ESCAPE
            {
                public uint hAdapter;
                public uint hDevice;
                public uint Type;
                public uint Flags;
                public IntPtr pPrivateDriverData;
                public uint PrivateDriverDataSize;
                public uint hContext;
            }

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            static extern bool EnumDisplayDevices(string? lpDevice, int iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, int dwFlags);
            [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
            static extern IntPtr CreateDC(string? lpszDriver, string lpszDevice, string? lpszOutput, IntPtr lpInitData);
            [DllImport("gdi32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            static extern bool DeleteDC(IntPtr hdc);
            [DllImport("gdi32.dll")]
            static extern int D3DKMTOpenAdapterFromHdc(ref D3DKMT_OPENADAPTERFROMHDC data);
            [DllImport("gdi32.dll")]
            static extern int D3DKMTCloseAdapter(ref D3DKMT_CLOSEADAPTER data);
            [DllImport("gdi32.dll")]
            static extern int D3DKMTEscape(ref D3DKMT_ESCAPE data);

            static string GetActiveIntelDisplay()
            {
                var matches = new List<string>();
                for (int i = 0; ; i++)
                {
                    var dev = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                    if (!EnumDisplayDevices(null, i, ref dev, 0)) break;
                    if ((dev.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0) continue;
                    if (!string.IsNullOrEmpty(dev.DeviceID) && dev.DeviceID.IndexOf("VEN_8086", StringComparison.OrdinalIgnoreCase) >= 0)
                        matches.Add(dev.DeviceName);
                }
                if (matches.Count == 0) throw new InvalidOperationException(Lang.S("ErrNoActiveDisplay"));
                return matches[0];
            }

            public static VrrState Invoke(uint operation)
            {
                string displayName = GetActiveIntelDisplay();
                IntPtr hdc = IntPtr.Zero;
                uint adapterHandle = 0;
                IntPtr privateData = IntPtr.Zero;
                try
                {
                    hdc = CreateDC(null, displayName, null, IntPtr.Zero);
                    if (hdc == IntPtr.Zero) throw new InvalidOperationException("CreateDC failed");
                    var open = new D3DKMT_OPENADAPTERFROMHDC { hDc = hdc };
                    int openStatus = D3DKMTOpenAdapterFromHdc(ref open);
                    if (openStatus != 0 || open.hAdapter == 0)
                        throw new InvalidOperationException($"D3DKMTOpenAdapter: 0x{(uint)openStatus:X8}");
                    adapterHandle = open.hAdapter;

                    var payload = new byte[PrivateDataSize];
                    Buffer.BlockCopy(BitConverter.GetBytes(DisplayEscapeMajor), 0, payload, 8, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(VrrEscapeMinor), 0, payload, 12, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(operation), 0, payload, HeaderSize, 4);

                    privateData = Marshal.AllocHGlobal(payload.Length);
                    Marshal.Copy(payload, 0, privateData, payload.Length);
                    var escape = new D3DKMT_ESCAPE
                    {
                        hAdapter = adapterHandle,
                        Type = D3DKMT_ESCAPE_DRIVERPRIVATE,
                        pPrivateDriverData = privateData,
                        PrivateDriverDataSize = (uint)payload.Length
                    };
                    uint ntStatus = unchecked((uint)D3DKMTEscape(ref escape));
                    Marshal.Copy(privateData, payload, 0, payload.Length);

                    var state = new VrrState { NtStatus = ntStatus };
                    if (ntStatus == 0)
                    {
                        state.Supported = payload[20] == 1;
                        state.Enabled = payload[21] == 1;
                        state.HighFpsSolutionEnabled = payload[22] == 1;
                        state.LowFpsSolutionEnabled = payload[23] == 1;
                    }
                    return state;
                }
                finally
                {
                    if (privateData != IntPtr.Zero) Marshal.FreeHGlobal(privateData);
                    if (adapterHandle != 0)
                    {
                        var close = new D3DKMT_CLOSEADAPTER { hAdapter = adapterHandle };
                        D3DKMTCloseAdapter(ref close);
                    }
                    if (hdc != IntPtr.Zero) DeleteDC(hdc);
                }
            }
        }
    }
}

