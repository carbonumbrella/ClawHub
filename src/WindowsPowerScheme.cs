using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ClawHub
{
    internal static class WindowsPowerScheme
    {
        private static readonly Guid NoSubgroup = new("fea3413e-7e05-4911-9a71-700331f1c294");
        private static readonly Guid PersonalitySetting = new("245d8541-3943-4422-b025-13a784f679b7");

        internal static Guid Active()
        {
            Check(PowerGetActiveScheme(IntPtr.Zero, out IntPtr scheme));
            try { return Marshal.PtrToStructure<Guid>(scheme); }
            finally { LocalFree(scheme); }
        }

        internal static Guid Personality(Guid scheme)
        {
            var data = new byte[16];
            uint length = (uint)data.Length;
            Check(PowerReadACValue(IntPtr.Zero, in scheme, in NoSubgroup, in PersonalitySetting,
                out _, data, ref length));
            if (length != data.Length) throw new InvalidOperationException("Could not read the Windows plan personality.");
            return new Guid(data);
        }

        internal readonly record struct Setting(Guid Group, Guid Index, bool Battery = false, bool Optional = false);

        internal static uint? Read(Guid scheme, Setting setting) => ReadIndex(scheme, setting, defaults: false);
        internal static uint? ReadDefault(Guid personality, Setting setting) => ReadIndex(personality, setting, defaults: true);

        private static uint? ReadIndex(Guid scheme, Setting setting, bool defaults)
        {
            Guid group = setting.Group, index = setting.Index;
            uint code, value;
            if (defaults)
                code = setting.Battery
                    ? PowerReadDCDefaultIndex(IntPtr.Zero, in scheme, in group, in index, out value)
                    : PowerReadACDefaultIndex(IntPtr.Zero, in scheme, in group, in index, out value);
            else
                code = setting.Battery
                    ? PowerReadDCValueIndex(IntPtr.Zero, in scheme, in group, in index, out value)
                    : PowerReadACValueIndex(IntPtr.Zero, in scheme, in group, in index, out value);
            if (setting.Optional && code is 2 or 1168) return null;
            Check(code);
            return value;
        }

        internal static void Write(Guid scheme, Setting setting, uint value)
        {
            Guid group = setting.Group, index = setting.Index;
            Check(setting.Battery
                ? PowerWriteDCValueIndex(IntPtr.Zero, in scheme, in group, in index, value)
                : PowerWriteACValueIndex(IntPtr.Zero, in scheme, in group, in index, value));
        }

        internal static void Reapply(Guid scheme)
        {
            if (Active() != scheme) throw new InvalidOperationException("The active Windows power plan changed.");
            Check(PowerSetActiveScheme(IntPtr.Zero, in scheme));
        }

        private static void Check(uint code)
        {
            if (code != 0) throw new Win32Exception((int)code);
        }

        [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(IntPtr root, in Guid scheme);
        [DllImport("powrprof.dll")] private static extern uint PowerReadACValue(IntPtr root, in Guid scheme, in Guid group,
            in Guid setting, out uint type, byte[] buffer, ref uint length);
        [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr root, in Guid scheme, in Guid group, in Guid setting, out uint value);
        [DllImport("powrprof.dll")] private static extern uint PowerReadDCValueIndex(IntPtr root, in Guid scheme, in Guid group, in Guid setting, out uint value);
        [DllImport("powrprof.dll")] private static extern uint PowerReadACDefaultIndex(IntPtr root, in Guid personality, in Guid group, in Guid setting, out uint value);
        [DllImport("powrprof.dll")] private static extern uint PowerReadDCDefaultIndex(IntPtr root, in Guid personality, in Guid group, in Guid setting, out uint value);
        [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(IntPtr root, in Guid scheme, in Guid group, in Guid setting, uint value);
        [DllImport("powrprof.dll")] private static extern uint PowerWriteDCValueIndex(IntPtr root, in Guid scheme, in Guid group, in Guid setting, uint value);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
    }
}
