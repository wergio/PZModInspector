using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PZModInspector.Core.Logs;

/// <summary>A header line of a log, of any level: the key finds the same line in another log.</summary>
/// <param name="Time">Written in the line itself: "[time]" before it, "t:" after f:, or the startup date line.</param>
internal readonly record struct HeaderLine(int LineNumber, int Frame, ulong Key, DateTimeOffset? Time)
{
    /// <summary>
    /// FNV-1a of the line from the level on, without trailing spaces and dots: the DebugLog adds "[time] " before the line
    /// and "." after it (ZLogger.writeUnsafe).
    /// </summary>
    public static ulong KeyOf(ReadOnlySpan<char> line)
    {
        var hash = 14695981039346656037UL;
        foreach (var c in line.TrimEnd(" \t."))
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }
        return hash;
    }
}

/// <summary>
/// Gives each entry the time it was written. console.txt has no times, but the game writes the same lines with the time to
/// Zomboid\Logs\&lt;startup&gt;_DebugLog.txt (DebugLog.echoToLogFile). Both files start over when they grow too big (console.txt
/// at 5 MB by default, LimitSizeFileOutputStream; the DebugLog at 10 MB, ZLogger.checkSizeUnsafe), so only the lines still in
/// both get an exact time; the others lie between the closest known ones. The frame counter f: alone cannot give the time:
/// it counts rendered frames, so it follows the FPS, and it restarts at each world load.
/// </summary>
internal static partial class LogTimeline
{
    /// <summary>How far to look for a line missing from one of the two logs; this many misses in a row end the match.</summary>
    private const int Window = 200;

    /// <summary>DebugLog files tried, newest first.</summary>
    private const int Candidates = 3;

    /// <summary>The game writes each line to both files: a DebugLog last written much earlier or later is of another session.</summary>
    private static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(5);

    /// <summary>Up to this span between the moments around an entry the column shows the estimate, beyond it the span.</summary>
    public static readonly TimeSpan EstimateLimit = TimeSpan.FromMinutes(10);

    /// <param name="IsExact">False for the bounds: the session start from the DebugLog name, the file's last write.</param>
    private readonly record struct Anchor(int LineNumber, int Frame, DateTimeOffset Time, bool IsExact);

    public static LogFileContent Apply(string path, IReadOnlyList<LogEntry> entries, List<HeaderLine> headers)
    {
        var anchors = headers.Where(h => h.Time is not null).Select(h => new Anchor(h.LineNumber, h.Frame, h.Time!.Value, true)).ToList();
        string? source = null;
        // Logs of Zomboid\Logs have the time on every header: only console.txt needs its DebugLog.
        if (anchors.Count * 2 < headers.Count)
        {
            foreach (var log in DebugLogs(path))
            {
                var found = Align(headers, ReadHeaders(log));
                if (found.Count == 0)
                    continue;
                anchors.AddRange(found);
                if (StartupOf(log) is { } startup)
                    anchors.Add(new Anchor(0, -1, startup, false));
                source = log;
                break;
            }
        }
        if (anchors.Count == 0)
            return new LogFileContent(entries, null);

        // Nothing after the last line was written later than the file.
        var end = Math.Max(headers.Count > 0 ? headers[^1].LineNumber : 0, entries.Count > 0 ? entries[^1].LineNumber : 0) + 1;
        var modified = new DateTimeOffset(File.GetLastWriteTime(path));
        if (anchors.All(a => a.Time <= modified))
            anchors.Add(new Anchor(end, -1, modified, false));

        anchors.Sort((a, b) => a.LineNumber.CompareTo(b.LineNumber));
        var timed = entries.Select(e => e.Time is not null ? e : e with { Time = TimeOf(e, anchors) }).ToList();
        return new LogFileContent(timed, source);
    }

    private static LogTime TimeOf(LogEntry entry, List<Anchor> anchors)
    {
        // The first anchor at or after the entry.
        int low = 0, high = anchors.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (anchors[middle].LineNumber < entry.LineNumber)
                low = middle + 1;
            else
                high = middle;
        }
        if (low < anchors.Count && anchors[low].LineNumber == entry.LineNumber && anchors[low].IsExact)
            return LogTime.Exact(anchors[low].Time);
        Anchor? before = low > 0 ? anchors[low - 1] : null;
        Anchor? after = low < anchors.Count ? anchors[low] : null;
        return new LogTime(before?.Time, after?.Time, before is { } b && after is { } a ? Estimate(entry, b, a) : null);
    }

    /// <summary>By frame when both anchors are in the same world load and the entry between them, otherwise by line.</summary>
    private static DateTimeOffset Estimate(LogEntry entry, Anchor before, Anchor after)
    {
        double share;
        if (before.Frame >= 0 && after.Frame > before.Frame && entry.Frame >= before.Frame && entry.Frame <= after.Frame)
            share = (double)(entry.Frame - before.Frame) / (after.Frame - before.Frame);
        else if (entry.Frame > 0 && entry.Frame == before.Frame)
            share = 0;
        else if (entry.Frame > 0 && entry.Frame == after.Frame)
            share = 1;
        else
            share = (double)(entry.LineNumber - before.LineNumber) / Math.Max(1, after.LineNumber - before.LineNumber);
        return before.Time + (after.Time - before.Time) * share;
    }

    /// <summary>
    /// The header lines of console.txt found in the DebugLog. Both logs end at the same moment and start at different ones,
    /// so they are matched from the end; a line missing from one of them is skipped.
    /// </summary>
    private static List<Anchor> Align(List<HeaderLine> console, List<HeaderLine> log)
    {
        var found = new List<Anchor>();
        int i = console.Count - 1, j = log.Count - 1, misses = 0;
        while (i >= 0 && j >= 0 && misses < Window)
        {
            if (console[i].Key == log[j].Key)
            {
                found.Add(new Anchor(console[i].LineNumber, console[i].Frame, log[j].Time!.Value, true));
                i--;
                j--;
                misses = 0;
                continue;
            }
            if (Find(log, j - 1, console[i].Key) is var k and >= 0)
                j = k;
            else if (Find(console, i - 1, log[j].Key) is var c and >= 0)
                i = c;
            else
            {
                i--;
                j--;
                misses++;
            }
        }
        found.Reverse();
        return found;
    }

    private static int Find(List<HeaderLine> lines, int from, ulong key)
    {
        for (var i = from; i >= 0 && i > from - Window; i--)
        {
            if (lines[i].Key == key)
                return i;
        }
        return -1;
    }

    /// <summary>
    /// The DebugLogs next to console.txt, newest first. server-console.txt and coop-console.txt (the server of a co-op game)
    /// go with DebugLog-server.
    /// </summary>
    private static List<string> DebugLogs(string path)
    {
        var name = Path.GetFileName(path);
        var logs = Path.Combine(Path.GetDirectoryName(path) ?? "", "Logs");
        if (!name.EndsWith("console.txt", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(logs))
            return [];
        var pattern = name.Equals("console.txt", StringComparison.OrdinalIgnoreCase) ? "*DebugLog.txt" : "*DebugLog-server.txt";
        try
        {
            var modified = File.GetLastWriteTimeUtc(path);
            return new DirectoryInfo(logs).EnumerateFiles(pattern)
                .Where(f => (f.LastWriteTimeUtc - modified).Duration() <= MaxGap)
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(Candidates)
                .Select(f => f.FullName)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static List<HeaderLine> ReadHeaders(string path)
    {
        var headers = new List<HeaderLine>();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            ConsoleLogParser.Parse(ConsoleLogParser.ReadLines(reader), headers);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
        return headers.Where(h => h.Time is not null).ToList();
    }

    /// <summary>The game start in the DebugLog name, to the minute (ZomboidFileSystem.getStartupTimeStamp).</summary>
    private static DateTimeOffset? StartupOf(string path) =>
        StartupNameRegex().Match(Path.GetFileName(path)) is { Success: true } m
        && DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd_HH-mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var startup)
            ? new DateTimeOffset(startup)
            : null;

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2}_\d{2}-\d{2})_")]
    private static partial Regex StartupNameRegex();
}
