using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace ClawHub
{
    internal readonly record struct SleepStudyPeriod(DateTimeOffset Start, DateTimeOffset End)
    {
        public static SleepStudyPeriod FromTelemetry(SleepTelemetry telemetry)
        {
            var end = new DateTimeOffset(telemetry.Timestamp).ToUniversalTime();
            var start = telemetry.StartedAt is DateTime entry
                ? new DateTimeOffset(entry).ToUniversalTime()
                : end.AddSeconds(-telemetry.UninterruptedSec);
            return new(start, end);
        }
    }

    internal sealed record SleepActivity(string Name, long Ticks, string? DetailName, long DetailTicks);
    internal sealed record SleepStudySummary(SleepStudyPeriod Period, SleepActivity[] Activity,
        int? DrainMwh, double? DrainPercent, bool Partial);

    internal enum SleepStudyStatus { Complete, NoDetails, Cancelled, TimedOut, Failed }
    internal readonly record struct SleepStudyResult(SleepStudyStatus Status, SleepStudySummary? Summary = null);

    internal static class SleepStudy
    {
        private const string ReportPrefix = "sleepstudy-";
        private static readonly TimeSpan BoundaryTolerance = TimeSpan.FromSeconds(15);
        private static readonly string DataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClawHub", "SleepStudy");

        internal static SleepStudyResult Analyze(SleepStudyPeriod period) => Analyze(period, DataDirectory, Generate);

        internal static SleepStudyResult Analyze(SleepStudyPeriod period, string directory,
            Func<string, int, SleepStudyStatus> generate)
        {
            var cachePath = Path.Combine(directory, "last-summary.json");
            var cached = ReadCache(cachePath);
            if (cached is { Activity: not null } && cached.Period == period)
                return new(SleepStudyStatus.Complete, cached);

            string report = Path.Combine(directory, $"{ReportPrefix}{Guid.NewGuid():N}.xml");
            try
            {
                Directory.CreateDirectory(directory);
                int days = Math.Clamp((int)Math.Ceiling((DateTimeOffset.UtcNow - period.Start).TotalDays), 1, 28);
                var status = generate(report, days);
                if (status != SleepStudyStatus.Complete) return new(status);

                using var stream = File.OpenRead(report);
                var summary = Parse(stream, period);
                if (summary == null) return new(SleepStudyStatus.NoDetails);
                WriteCache(cachePath, summary);
                return new(SleepStudyStatus.Complete, summary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
            {
                return new(SleepStudyStatus.Failed);
            }
            finally { TryDelete(report); }
        }

        private static SleepStudyStatus Generate(string report, int days)
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe"))
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            foreach (string arg in new[] { "/sleepstudy", "/xml", "/duration",
                         days.ToString(CultureInfo.InvariantCulture), "/output", report })
                start.ArgumentList.Add(arg);

            try
            {
                var process = Process.Start(start);
                if (process == null) return SleepStudyStatus.Failed;
                if (!process.WaitForExit(60000))
                {
                    _ = process.WaitForExitAsync().ContinueWith(_ =>
                    {
                        process.Dispose();
                        TryDelete(report);
                    });
                    return SleepStudyStatus.TimedOut;
                }
                using (process)
                    return process.ExitCode == 0 ? SleepStudyStatus.Complete : SleepStudyStatus.Failed;
            }
            catch (Win32Exception ex)
            {
                return ex.NativeErrorCode == 1223 ? SleepStudyStatus.Cancelled : SleepStudyStatus.Failed;
            }
        }

        internal static SleepStudySummary? Parse(Stream stream, SleepStudyPeriod period)
        {
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            var root = XDocument.Load(reader).Root;
            if (root?.Name.LocalName != "SleepStudy") return null;

            XNamespace ns = root.Name.Namespace;
            var instances = root.Element(ns + "ScenarioInstances");
            if (instances == null) return null;
            // SleepStudy timestamps are UTC and its duration and activity are in 100 ns ticks.
            var sessions = instances.Elements(ns + "ScenarioInstance")
                .Where(item => (string?)item.Attribute("Type") == "Sleep")
                .Select(item => new { Item = item, Interval = ReadInterval(item) })
                .Where(item => item.Interval is SleepStudyPeriod interval && IsMatch(interval, period))
                .OrderBy(item => item.Interval!.Value.Start)
                .ToArray();
            if (sessions.Length == 0) return null;

            var activity = sessions.SelectMany(session => ReadActivities(session.Item, ns))
                .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(group =>
                {
                    string? detail = group.Select(item => item.DetailName).FirstOrDefault(name => name != null);
                    return new SleepActivity(group.Key, group.Sum(item => item.Ticks), detail,
                        group.Where(item => item.DetailName == detail).Sum(item => item.DetailTicks));
                })
                .OrderByDescending(item => item.Ticks)
                .Take(3)
                .ToArray();

            long coveredTicks = 0;
            var coveredUntil = period.Start;
            foreach (var session in sessions)
            {
                var interval = session.Interval!.Value;
                var from = interval.Start > coveredUntil ? interval.Start : coveredUntil;
                var to = interval.End < period.End ? interval.End : period.End;
                if (to <= from) continue;
                coveredTicks += (to - from).Ticks;
                coveredUntil = to;
            }
            bool partial = coveredTicks + BoundaryTolerance.Ticks < (period.End - period.Start).Ticks;

            int? drainMwh = 0;
            double? drainPercent = 0;
            foreach (var session in sessions)
            {
                var item = session.Item;
                if (partial || (string?)item.Attribute("Ac") != "0" ||
                    (string?)item.Attribute("BatteryCountChanged") == "1" ||
                    !int.TryParse((string?)item.Attribute("EntryFullCapacity"), out int capacity) ||
                    !int.TryParse((string?)item.Attribute("EntryRemainingCapacity"), out int before) ||
                    !int.TryParse((string?)item.Attribute("ExitRemainingCapacity"), out int after) ||
                    capacity <= 0 || after <= 0 || before < after)
                {
                    drainMwh = null;
                    drainPercent = null;
                    break;
                }
                drainMwh += before - after;
                drainPercent += (before - after) * 100.0 / capacity;
            }
            return new(period, activity, drainMwh, drainPercent, partial);
        }

        private static SleepStudyPeriod? ReadInterval(XElement item)
        {
            if (!DateTimeOffset.TryParse((string?)item.Attribute("TimeStamp"), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var start) ||
                !long.TryParse((string?)item.Attribute("Duration"), out long ticks) ||
                ticks <= 0 || ticks > DateTimeOffset.MaxValue.Ticks - start.UtcTicks)
                return null;
            start = start.ToUniversalTime();
            return new(start, start.AddTicks(ticks));
        }

        private static bool IsMatch(SleepStudyPeriod session, SleepStudyPeriod requested)
        {
            var start = session.Start > requested.Start ? session.Start : requested.Start;
            var end = session.End < requested.End ? session.End : requested.End;
            return session.Start - requested.Start >= -BoundaryTolerance &&
                session.End - requested.End <= BoundaryTolerance &&
                end > start && (end - start).Ticks >= (session.End - session.Start).Ticks / 2;
        }

        private static IEnumerable<SleepActivity> ReadActivities(XElement session, XNamespace ns)
        {
            var top = session.Element(ns + "TopBlockers");
            if (top == null) yield break;
            foreach (var component in top.Elements(ns + "TopBlocker"))
            {
                var name = ((string?)component.Attribute("Name"))?.Trim();
                if (string.IsNullOrEmpty(name) || !long.TryParse((string?)component.Attribute("ActiveTime"), out long ticks)
                    || ticks <= 0)
                    continue;

                // Device children overlap their parent. Preserve the SSD as detail on the PCIe row.
                var id = (string?)component.Attribute("Id");
                var detail = id == null || !name.Contains("PCI Express", StringComparison.OrdinalIgnoreCase) ? null
                    : session.Element(ns + "Devices")?.Elements(ns + "Device")
                        .FirstOrDefault(device => (string?)device.Attribute("Id") == id)
                        ?.Element(ns + "Blockers")?.Elements(ns + "Blocker")
                        .FirstOrDefault(item => ((string?)item.Attribute("Name"))?.Contains("NVM Express",
                            StringComparison.OrdinalIgnoreCase) == true);
                long.TryParse((string?)detail?.Attribute("ActiveTime"), out long detailTicks);
                yield return new(name, ticks, (string?)detail?.Attribute("Name"), detailTicks);
            }
        }

        private static SleepStudySummary? ReadCache(string path)
        {
            try { return JsonSerializer.Deserialize<SleepStudySummary>(File.ReadAllText(path)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
        }

        private static void WriteCache(string path, SleepStudySummary summary)
        {
            string staging = path + ".tmp";
            try
            {
                File.WriteAllText(staging, JsonSerializer.Serialize(summary));
                File.Move(staging, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            finally { TryDelete(staging); }
        }

        internal static void CleanupAbandonedReports() => CleanupAbandonedReports(DataDirectory);

        internal static void CleanupAbandonedReports(string directory)
        {
            try
            {
                foreach (string path in Directory.EnumerateFiles(directory, ReportPrefix + "*.xml"))
                    if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path).AsSpan(ReportPrefix.Length), "N", out _))
                        TryDelete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
