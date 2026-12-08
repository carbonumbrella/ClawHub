using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ClawHub
{
    internal enum ClawTweaksState { Missing, NotReady, Ready, Patched, AlreadySupported, Unsupported }

    internal static class ClawTweaksResolutionPatch
    {
        private const string HelperName = "XboxGamingBarHelper";
        private const string TaskName = @"\ClawTweaks\ClawTweaksHelper";
        private const string BackupSuffix = ".clawhub-original.bak";
        private static readonly string[] ExtraModes = ["1600x1000", "1536x960"];
        private enum Outcome { Changed, Unchanged, Missing, Unsupported, Conflict, NeedsElevation, Locked, RestartNeeded }

        public static ClawTweaksState GetState()
        {
            try
            {
                string? helper = FindHelper(out var unavailable);
                if (helper == null) return unavailable;
                byte[] current = File.ReadAllBytes(helper);
                byte[] patched = PatchHelper(current);
                if (!ReferenceEquals(current, patched)) return ClawTweaksState.Ready;
                return ReadOwnedBackup(helper, current) != null
                    ? ClawTweaksState.Patched : ClawTweaksState.AlreadySupported;
            }
            catch { return ClawTweaksState.Unsupported; }
        }

        public static (bool Ok, string Message) Change(bool restore)
        {
            Outcome outcome = ChangeLocal(restore);
            if (outcome == Outcome.NeedsElevation)
            {
                string? executable = Environment.ProcessPath;
                if (executable == null) return (false, Lang.S("UacFail"));
                var start = new ProcessStartInfo(executable)
                {
                    UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
                };
                if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
                    start.Arguments = $"\"{Path.Combine(AppContext.BaseDirectory, "ClawHub.dll")}\" ";
                start.Arguments += restore ? "--restore-clawtweaks-resolutions" : "--patch-clawtweaks-resolutions";
                try
                {
                    using var worker = Process.Start(start);
                    if (worker == null) return (false, Lang.S("UacFail"));
                    if (!worker.WaitForExit(30000)) return (false, Lang.S("TimeoutErr"));
                    outcome = Enum.IsDefined(typeof(Outcome), worker.ExitCode) ? (Outcome)worker.ExitCode : Outcome.Locked;
                }
                catch (Exception ex) { return (false, ex.Message); }
            }

            string changed = Lang.S(restore ? "ClawTweaksRestored" : "ClawTweaksApplied");
            return outcome switch
            {
                Outcome.Changed => (true, changed),
                Outcome.RestartNeeded => (true, changed + " " + Lang.S("ClawTweaksRestartNeeded")),
                Outcome.Unchanged => (true, Lang.S(restore ? "ClawTweaksNoPatch" : "ClawTweaksAlreadySupported")),
                Outcome.Missing => (false, Lang.S("ClawTweaksMissing")),
                Outcome.Unsupported => (false, Lang.S("ClawTweaksUnsupported")),
                Outcome.Conflict => (false, Lang.S("ClawTweaksChanged")),
                _ => (false, Lang.S("ClawTweaksLocked"))
            };
        }

        internal static int RunElevated(bool restore) => (int)ChangeLocal(restore, elevated: true);

        private static string? FindHelper(out ClawTweaksState unavailable)
        {
            unavailable = ClawTweaksState.Missing;
            string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
            if (!Directory.Exists(packages)) return null;
            var families = Directory.GetDirectories(packages, "MSIClaw.ClawTweaks_*");
            if (families.Length == 0) return null;
            var helpers = families
                .Select(dir => Path.Combine(dir, "LocalCache", "ClawTweaks", "Helper", HelperName + ".exe"))
                .Where(File.Exists).Take(2).ToArray();
            unavailable = helpers.Length == 0 ? ClawTweaksState.NotReady : ClawTweaksState.Unsupported;
            return helpers.Length == 1 ? helpers[0] : null;
        }

        private static byte[]? ReadOwnedBackup(string helper, byte[] current)
        {
            string path = helper + BackupSuffix;
            if (!File.Exists(path)) return null;
            byte[] original = File.ReadAllBytes(path);
            byte[] expected = PatchHelper(original);
            return !ReferenceEquals(original, expected) && expected.AsSpan().SequenceEqual(current) ? original : null;
        }

        private static Outcome ChangeLocal(bool restore, bool elevated = false)
        {
            string? staged = null;
            bool restart = false;
            Outcome result;
            try
            {
                string? helper = FindHelper(out var unavailable);
                if (helper == null)
                    return unavailable == ClawTweaksState.Unsupported ? Outcome.Unsupported : Outcome.Missing;
                if (!restore && !DisplayEngine.IsCustomResolutionInstalled()) return Outcome.Conflict;
                byte[] current = File.ReadAllBytes(helper);
                byte[]? replacement = restore ? ReadOwnedBackup(helper, current) : PatchHelper(current);
                if (replacement == null || ReferenceEquals(current, replacement)) return Outcome.Unchanged;

                staged = helper + $".{Guid.NewGuid():N}.tmp";
                File.WriteAllBytes(staged, replacement);
                if (HelperIsRunning())
                {
                    if (!RunTask("/End")) return elevated ? Outcome.Locked : Outcome.NeedsElevation;
                    restart = true;
                    for (int i = 0; i < 20 && HelperIsRunning(); i++) Thread.Sleep(100);
                }

                // The widget may have refreshed its cache while the patch was being prepared.
                if (!File.ReadAllBytes(helper).AsSpan().SequenceEqual(current)) result = Outcome.Conflict;
                else
                {
                    File.Replace(staged, helper, restore ? null : helper + BackupSuffix);
                    if (restore) TryDelete(helper + BackupSuffix);
                    result = Outcome.Changed;
                }
            }
            catch (BadImageFormatException) { result = Outcome.Unsupported; }
            catch (InvalidDataException) { result = Outcome.Unsupported; }
            catch (UnauthorizedAccessException) { result = elevated ? Outcome.Locked : Outcome.NeedsElevation; }
            catch (IOException) { result = elevated ? Outcome.Locked : Outcome.NeedsElevation; }
            catch { result = Outcome.Unsupported; }
            finally
            {
                if (staged != null) TryDelete(staged);
            }

            if (restart && !RunTask("/Run") && result == Outcome.Changed) return Outcome.RestartNeeded;
            return result;
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private static bool HelperIsRunning()
        {
            using var self = Process.GetCurrentProcess();
            var helpers = Process.GetProcessesByName(HelperName);
            try { return helpers.Any(helper => helper.SessionId == self.SessionId && !helper.HasExited); }
            finally { foreach (var helper in helpers) helper.Dispose(); }
        }

        private static bool RunTask(string action)
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(
                    Path.Combine(Environment.SystemDirectory, "schtasks.exe"), $"{action} /TN \"{TaskName}\"")
                { UseShellExecute = false, CreateNoWindow = true });
                return process != null && process.WaitForExit(5000) && process.ExitCode == 0;
            }
            catch { return false; }
        }

        internal static byte[] PatchHelper(byte[] bytes)
        {
            using var input = new MemoryStream(bytes);
            using var assembly = AssemblyDefinition.ReadAssembly(input);
            var type = assembly.MainModule.GetType("XboxGamingBarHelper.Windows.User32");
            var constructor = type?.Methods.SingleOrDefault(method => method.IsConstructor && method.IsStatic && method.HasBody);
            if (constructor == null) throw new InvalidDataException("Missing ClawTweaks initializer.");

            var instructions = constructor.Body.Instructions;
            var stores = instructions.Where(item => item.OpCode == OpCodes.Stsfld &&
                item.Operand is FieldReference field && field.Name == "CuratedResolutions" &&
                field.DeclaringType.FullName == type!.FullName && field.FieldType.FullName == "System.String[]").ToArray();
            if (stores.Length != 1) throw new InvalidDataException("Unrecognized ClawTweaks resolution field.");

            var store = stores[0];
            var starts = instructions.Take(instructions.IndexOf(store)).Where(item => item.OpCode == OpCodes.Newarr &&
                item.Operand is TypeReference element && element.FullName == "System.String").ToArray();
            if (starts.Length == 0) throw new InvalidDataException("Missing ClawTweaks resolution array.");
            var array = starts[^1];
            var length = array.Previous;
            int count = ReadInteger(length);
            var modes = new List<(Instruction Start, Instruction Index, string Mode)>();
            for (var item = array.Next; item != store; item = item.Next.Next.Next.Next)
            {
                if (item == null || item.OpCode != OpCodes.Dup || item.Next == null ||
                    ReadInteger(item.Next) != modes.Count || item.Next.Next?.OpCode != OpCodes.Ldstr ||
                    item.Next.Next.Operand is not string mode || item.Next.Next.Next?.OpCode != OpCodes.Stelem_Ref)
                    throw new InvalidDataException("Unrecognized ClawTweaks resolution array.");
                modes.Add((item, item.Next, mode));
            }
            if (count <= 0 || modes.Count != count) throw new InvalidDataException("Invalid ClawTweaks resolution count.");

            string[] missing = ExtraModes.Where(mode => !modes.Any(item => item.Mode == mode)).ToArray();
            if (missing.Length == 0) return bytes;
            int insert = modes.FindIndex(item => item.Mode is "1440x900" or "1280x800");
            if (insert < 0) insert = modes.Count;

            var il = constructor.Body.GetILProcessor();
            var anchor = insert < modes.Count ? modes[insert].Start : store;
            length.OpCode = OpCodes.Ldc_I4;
            length.Operand = count + missing.Length;
            for (int i = 0; i < missing.Length; i++)
            {
                il.InsertBefore(anchor, il.Create(OpCodes.Dup));
                il.InsertBefore(anchor, il.Create(OpCodes.Ldc_I4, insert + i));
                il.InsertBefore(anchor, il.Create(OpCodes.Ldstr, missing[i]));
                il.InsertBefore(anchor, il.Create(OpCodes.Stelem_Ref));
            }
            for (int i = insert; i < modes.Count; i++)
            {
                modes[i].Index.OpCode = OpCodes.Ldc_I4;
                modes[i].Index.Operand = i + missing.Length;
            }
            using var output = new MemoryStream();
            assembly.Write(output);
            return output.ToArray();
        }

        private static int ReadInteger(Instruction? item) => item?.OpCode.Code switch
        {
            Code.Ldc_I4_0 => 0, Code.Ldc_I4_1 => 1, Code.Ldc_I4_2 => 2, Code.Ldc_I4_3 => 3,
            Code.Ldc_I4_4 => 4, Code.Ldc_I4_5 => 5, Code.Ldc_I4_6 => 6, Code.Ldc_I4_7 => 7,
            Code.Ldc_I4_8 => 8, Code.Ldc_I4_S => (sbyte)item.Operand, Code.Ldc_I4 => (int)item.Operand,
            _ => throw new InvalidDataException("Unrecognized ClawTweaks array index.")
        };
    }
}
