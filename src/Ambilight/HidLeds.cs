using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace ClawHub
{
    /// <summary>MSI Claw controller LEDs over the vendor HID interface (VID 0DB0: PID 1902 MI_00 COL02, or
    /// PID 1901 MI_01 in XInput mode, e.g. the Claw A8). Protocol from claw_ambilight.py (verified by live probe): report 0x0F, header
    /// 0x3C, command 0x21 (write RAM profile), 9 LEDs, 4 identical frames so the static profile never cycles.</summary>
    public sealed class HidLeds : IDisposable
    {
        public const int LedCount = 9;
        const byte ReportId = 0x0F, Header = 0x3C, CmdWriteRam = 0x21, ModeStatic = 0x01;
        const ushort CurrentRgbAddress = 0x024A, LegacyRgbAddress = 0x01FA;

        SafeFileHandle? _h;
        ushort _rgbAddress;

        [StructLayout(LayoutKind.Sequential)]
        struct HidAttributes
        {
            public int Size;
            public ushort VendorId, ProductId, VersionNumber;
        }

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        static extern bool HidD_GetAttributes(SafeFileHandle h, ref HidAttributes attributes);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool WriteFile(SafeFileHandle h, byte[] buf, int len, out int written, IntPtr ovl);

        internal static bool IsCurrentModelTested()
        {
            try
            {
                var model = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS",
                    "SystemProductName", null) as string;
                return IsTestedModel(model);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
            {
                return false;
            }
        }

        internal static bool IsTestedModel(string? model)
        {
            string name = model?.Trim().ToUpperInvariant() ?? "";
            return name is "CLAW 8 AI+" or "CLAW 8 AI+ A2VM" or "CLAW A8" or "CLAW A8 BZ2EM"
                || name.StartsWith("CLAW 8 AI+ A2VM-", StringComparison.Ordinal)
                || name.StartsWith("CLAW A8 BZ2EM-", StringComparison.Ordinal);
        }

        /// <summary>The vendor interface takes the same LED command in both controller modes:
        /// PID 1902 MI_00 COL02 (Claw 8 AI+ as set up by ClawTweaks) and PID 1901 MI_01, the Xbox 360 (XInput)
        /// mode the Claw A8 runs in (found with tools\Probe-ClawLeds.ps1, sticks lit on the A8).
        /// All instances of each, the registry keeps unplugged ones too: Open() takes the first that opens.</summary>
        public static IEnumerable<string> DevicePaths()
        {
            using var hid = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\HID");
            if (hid == null) yield break;
            var subs = hid.GetSubKeyNames();
            foreach (Func<string, bool> match in new Func<string, bool>[]
                     {
                         u => u.Contains("VID_0DB0&PID_1902&MI_00") && u.Contains("COL02"),
                         u => u.EndsWith("VID_0DB0&PID_1901&MI_01"),
                     })
                foreach (string sub in subs)
                {
                    if (!match(sub.ToUpperInvariant())) continue;
                    using var inst = hid.OpenSubKey(sub);
                    foreach (string id in inst?.GetSubKeyNames() ?? Array.Empty<string>())
                        yield return $@"\\?\hid#{sub.ToLowerInvariant()}#{id.ToLowerInvariant()}#{{4d1e55b2-f16f-11cf-88cb-001111000030}}";
                }
        }

        public static string? FindDevicePath()
        {
            foreach (string p in DevicePaths())
            {
                using var h = CreateFileW(p, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (!h.IsInvalid) return p;
            }
            return null;
        }

        bool Open()
        {
            _h?.Dispose();
            _h = null;
            foreach (string path in DevicePaths())
            {
                var handle = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (handle.IsInvalid)
                {
                    handle.Dispose();
                    continue;
                }
                var attributes = new HidAttributes { Size = Marshal.SizeOf<HidAttributes>() };
                _rgbAddress = HidD_GetAttributes(handle, ref attributes)
                    ? RgbAddressForVersion(attributes.VersionNumber)
                    : CurrentRgbAddress;
                _h = handle;
                return true;
            }
            return false;
        }

        // USB bcdDevice thresholds from the Linux hid-msi driver; retain the current layout when no version is available.
        static ushort RgbAddressForVersion(ushort version) =>
            version is 0 or >= 0x0300 or (>= 0x0217 and < 0x0300) or (>= 0x0166 and < 0x0200)
                ? CurrentRgbAddress : LegacyRgbAddress;

        /// <summary>rgb: 27 bytes (9 LEDs x RGB). brightness 0..100.</summary>
        public bool Write(ReadOnlySpan<byte> rgb, int brightness)
        {
            if ((_h == null || _h.IsInvalid) && !Open()) return false;
            byte[][] blocks = Blocks(rgb, brightness, _rgbAddress);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool failed = false;
                foreach (byte[] block in blocks)
                {
                    if (!WriteFile(_h!, block, block.Length, out int written, IntPtr.Zero) || written != block.Length)
                    {
                        failed = true;
                        break;
                    }
                }
                if (!failed) return true;
                if (attempt == 0)
                {
                    ushort previousAddress = _rgbAddress;
                    if (!Open()) return false;
                    if (_rgbAddress != previousAddress) blocks = Blocks(rgb, brightness, _rgbAddress);
                }
            }
            return false;
        }

        public void Off() => Write(new byte[LedCount * 3], 0);

        static byte[] WriteReport(int address, int dataLength)
        {
            var report = new byte[64];
            report[0] = ReportId;
            report[3] = Header;
            report[4] = CmdWriteRam;
            report[5] = 0x01;
            BinaryPrimitives.WriteUInt16BigEndian(report.AsSpan(6), (ushort)address);
            report[8] = (byte)dataLength;
            return report;
        }

        static byte[][] Blocks(ReadOnlySpan<byte> rgb, int brightness, ushort address)
        {
            var blocks = new byte[4][];
            var b0 = WriteReport(address, 32);
            b0[10] = ModeStatic; b0[11] = LedCount; b0[12] = 0x03;
            b0[13] = (byte)Math.Clamp(brightness, 0, 100);
            rgb.CopyTo(b0.AsSpan(14));
            blocks[0] = b0;
            for (int i = 0; i < 3; i++)
            {
                var b = WriteReport(address + 32 + i * 27, rgb.Length);
                rgb.CopyTo(b.AsSpan(9));
                blocks[i + 1] = b;
            }
            return blocks;
        }

        public void Dispose()
        {
            _h?.Dispose();
            _h = null;
        }
    }
}
