using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PZModInspector.Core.Logs;

public enum LogSeverity
{
    Warning,
    Error,
}

/// <summary>
/// A frame of Lua code in the log: "Lua((MOD: name)).function(file.lua:line)" or "Lua(Vanilla).function(...)".
/// Warnings about require() give the file in place of the function: "Lua((MOD: name)).file.lua".
/// </summary>
/// <param name="ModName">The mod's name= as the game prints it; null for vanilla code.</param>
/// <param name="ModNameIsEnd">
/// Only the part after the last "." of the name: in the "at ..." column the game keeps what follows the last "." of
/// "Lua((MOD:name))", so "Bicycle Mod [B42.15+/MP] Bicycle!" becomes "15+/MP] Bicycle!".
/// </param>
public sealed record LuaFrame(string? ModName, string Function, string? File, int? Line, bool ModNameIsEnd = false)
{
    public override string ToString()
    {
        var where = File is null || (File == Function && Line is null) ? "" : Line is null ? $" ({File})" : $" ({File}:{Line})";
        var mod = ModName is null ? "Vanilla" : "MOD: " + (ModNameIsEnd ? "…" : "") + ModName;
        return $"{mod} · {Function}{where}";
    }
}

/// <summary>
/// When an entry was written: exact when its line carries the time (the logs of Zomboid\Logs, "t:") or is found in the
/// DebugLog of the same game session; otherwise between the closest known moments before and after it.
/// </summary>
/// <param name="Earliest">Null when nothing before the entry has a known time.</param>
/// <param name="Latest">Null when nothing after the entry has a known time.</param>
/// <param name="Estimate">Between the two, by frame (f:N) when it can, otherwise by line; null without both.</param>
public sealed record LogTime(DateTimeOffset? Earliest, DateTimeOffset? Latest, DateTimeOffset? Estimate)
{
    public static LogTime Exact(DateTimeOffset time) => new(time, time, time);

    public bool IsExact => Earliest is not null && Earliest == Latest;
}

/// <summary>
/// An ERROR or WARN line of console.txt with the lines that follow it (stack traces), or a Java stack trace printed without
/// a header (category "Java").
/// </summary>
/// <param name="LineNumber">1-based line in the file.</param>
/// <param name="Frame">The game frame counter (f:N): equal values come from the same moment; it restarts at each world load.</param>
public sealed record LogEntry(int LineNumber, LogSeverity Severity, string Category, int Frame, string? Location, string Message,
    IReadOnlyList<string> Details)
{
    /// <summary>Lua frames found in the location, the message and the stack trace, innermost first.</summary>
    public IReadOnlyList<LuaFrame> LuaFrames { get; init; } = [];

    /// <summary>First Java exception line, e.g. "java.lang.RuntimeException: Object tried to call nil in ...".</summary>
    public string? Exception { get; init; }

    public LogTime? Time { get; init; }

    /// <summary>"Location > message"; when the message only says "Exception thrown", the exception of the next line follows it.</summary>
    public static string Describe(string? location, string message, string? exception)
    {
        var text = location is null ? message : $"{location} > {message}";
        return exception is not null && message.StartsWith("Exception thrown", StringComparison.Ordinal) && !message.Contains(exception)
            ? $"{text}: {exception}"
            : text;
    }
}

/// <summary>Entries that differ only by numbers (coordinates, ids, counters): the game often repeats an error every frame.</summary>
public sealed record LogGroup(LogEntry First, int Count, LogEntry Last)
{
    public int LastLineNumber => Last.LineNumber;

    /// <summary>The first line of every entry of the group, in file order.</summary>
    public IReadOnlyList<int> LineNumbers { get; init; } = [];
}

/// <summary>The entries of a log file.</summary>
/// <param name="TimeSource">The DebugLog of Zomboid\Logs the times of console.txt come from, when one was found.</param>
public sealed record LogFileContent(IReadOnlyList<LogEntry> Entries, string? TimeSource);

/// <summary>
/// Reads the game's console.txt (or a log from Zomboid\Logs). Only ERROR and WARN entries are kept, plus the Java stack traces
/// printed without a header.
/// </summary>
public static partial class ConsoleLogParser
{
    /// <summary>Category of the Java stack traces printed straight to the console, without the game's header.</summary>
    public const string JavaCategory = "Java";

    public static LogFileContent ReadFile(string path)
    {
        var headers = new List<HeaderLine>();
        IReadOnlyList<LogEntry> entries;
        // The game keeps console.txt open while it runs.
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream, Encoding.UTF8))
            entries = Parse(ReadLines(reader), headers);
        return LogTimeline.Apply(path, entries, headers);
    }

    public static IReadOnlyList<LogEntry> Parse(IEnumerable<string> lines) => Parse(lines, null);

    /// <param name="headers">Receives every header line, of any level, for <see cref="LogTimeline"/>.</param>
    internal static IReadOnlyList<LogEntry> Parse(IEnumerable<string> lines, List<HeaderLine>? headers)
    {
        var entries = new List<LogEntry>();
        OpenEntry? open = null;
        var details = new List<string>();
        // Of the last header: a stack trace without header gets it.
        var frame = 0;

        void Flush()
        {
            if (open is null)
                return;
            var (location, message) = (open.Location, open.Message);
            // DebugLogStream.printException puts the caller in the message: "Caller.method> Exception thrown".
            if (location is null && ThrownRegex().Match(message) is { Success: true } thrown)
                (location, message) = (thrown.Groups["loc"].Value.Trim(), thrown.Groups["msg"].Value);
            var frames = new List<LuaFrame>();
            foreach (var text in new[] { location, message }.Concat(details))
            {
                if (text is null)
                    continue;
                foreach (Match m in FrameRegex().Matches(text))
                {
                    var luaFrame = ToFrame(m);
                    if (frames.Count == 0 || frames[^1] != luaFrame)
                        frames.Add(luaFrame);
                }
            }
            if (location is not null && !location.Contains("Lua(", StringComparison.Ordinal)
                                     && CutFrameRegex().Match(location) is { Success: true } cut)
                frames.Insert(0, ToFrame(cut) with { ModNameIsEnd = true });
            // The message names the function, the stack trace adds file and line: keep the second.
            frames.RemoveAll(f => f.File is null && frames.Any(g => g.File is not null && g.ModName == f.ModName && g.Function == f.Function));
            // Warnings print the exception in the message ("Exception thrown java.lang..."), errors on the next line.
            var exception = open.Category == JavaCategory ? RawExceptionRegex().Match(message).Groups["ex"].Value.Trim()
                : ExceptionInMessageRegex().Match(message) is { Success: true } inMessage ? inMessage.Groups["ex"].Value.Trim()
                : details.FirstOrDefault(d => ExceptionRegex().IsMatch(d));
            entries.Add(new LogEntry(open.LineNumber, open.Severity, open.Category, open.Frame, location, message, details)
            {
                LuaFrames = frames,
                Exception = exception,
                Time = open.Time is { } time ? LogTime.Exact(time) : null,
            });
            open = null;
            details = [];
        }

        var number = 0;
        foreach (var line in lines)
        {
            number++;
            var m = HeaderRegex().Match(line);
            if (m.Success)
            {
                Flush();
                frame = int.Parse(m.Groups["frame"].Value, CultureInfo.InvariantCulture);
                var level = m.Groups["level"].Value;
                var message = m.Groups["msg"].Value.Trim();
                var time = TimeOf(m, level, message);
                headers?.Add(new HeaderLine(number, frame, HeaderLine.KeyOf(line.AsSpan(m.Groups["level"].Index)), time));
                if (level is "ERROR" or "WARN")
                {
                    open = new OpenEntry(number, level == "ERROR" ? LogSeverity.Error : LogSeverity.Warning, m.Groups["cat"].Value, frame,
                        m.Groups["loc"].Success ? m.Groups["loc"].Value.Trim() : null, message, time, IsRawTrace: false);
                }
                continue;
            }
            // e.printStackTrace() writes to the console without the game's header (and not to the DebugLog).
            if (RawExceptionRegex().IsMatch(line))
            {
                Flush();
                open = new OpenEntry(number, LogSeverity.Error, JavaCategory, frame, null, line.Trim(), null, IsRawTrace: true);
                continue;
            }
            if (open is null)
                continue;
            if (open.IsRawTrace && !TraceLineRegex().IsMatch(line))
            {
                Flush();
                continue;
            }
            if (line.Trim() is { Length: > 0 } detail)
                details.Add(detail);
        }
        Flush();
        return entries;
    }

    public static IReadOnlyList<LogGroup> Group(IEnumerable<LogEntry> entries)
    {
        var groups = new Dictionary<string, List<LogEntry>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var e in entries)
        {
            var key = string.Join('\u001f', e.Severity, e.Category, Normalize(e.Location), Normalize(e.Message), Normalize(e.Exception),
                e.LuaFrames.FirstOrDefault()?.ToString());
            if (!groups.TryGetValue(key, out var group))
            {
                groups[key] = group = [];
                order.Add(key);
            }
            group.Add(e);
        }
        return order.Select(k => groups[k])
            .Select(g => new LogGroup(g[0], g.Count, g[^1]) { LineNumbers = g.Select(e => e.LineNumber).ToList() })
            .ToList();
    }

    /// <summary>An entry whose details are still being read.</summary>
    private sealed record OpenEntry(int LineNumber, LogSeverity Severity, string Category, int Frame, string? Location, string Message,
        DateTimeOffset? Time, bool IsRawTrace);

    /// <summary>
    /// The time a header line carries: "[24-10-26 01:24:17.527]" before it (ZLogger, Zomboid\Logs), "t:millis" after f: (option
    /// LogTimeMsEnabled), or the message itself for the line with the date the game prints at startup ("24-10-2026 00:46:12").
    /// </summary>
    private static DateTimeOffset? TimeOf(Match header, string level, string message)
    {
        if (header.Groups["time"].Success && DateTime.TryParseExact(header.Groups["time"].Value.Trim(), "dd-MM-yy HH:mm:ss.fff",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var logged))
            return new DateTimeOffset(logged);
        if (header.Groups["t"].Success && long.TryParse(header.Groups["t"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var millis))
            return DateTimeOffset.FromUnixTimeMilliseconds(millis).ToLocalTime();
        if (level == "LOG" && StartupRegex().IsMatch(message) && DateTime.TryParseExact(message.TrimEnd('.'), "dd-MM-yyyy HH:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var startup))
            return new DateTimeOffset(startup);
        return null;
    }

    private static LuaFrame ToFrame(Match m)
    {
        var mod = m.Groups["mod"].Success ? m.Groups["mod"].Value.Trim() : null;
        var function = m.Groups["func"].Value;
        if (m.Groups["file"].Success)
            return new LuaFrame(mod, function, m.Groups["file"].Value, int.Parse(m.Groups["line"].Value, CultureInfo.InvariantCulture));
        return function.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)
            ? new LuaFrame(mod, function, function, null)
            : new LuaFrame(mod, function, null, null);
    }

    private static string Normalize(string? text) => text is null ? "" : NumberRegex().Replace(text, "#");

    internal static IEnumerable<string> ReadLines(StreamReader reader)
    {
        while (reader.ReadLine() is { } line)
            yield return line;
    }

    /// <summary>
    /// "ERROR: General      f:0 at Location.method      > message" (DebugLog.formatLogStringForConsole). Location optional; after
    /// f: there can be "t:millis" and "st:server time" (in multiplayer; B41 put ", t:millis").
    /// The logs in Zomboid\Logs put the time first: "[18-10-26 12:43:47.340] ERROR: ..."; the lines that follow do not have it.
    /// </summary>
    [GeneratedRegex(@"^(?:\[(?<time>[^\]]*)\]\s*)?(?<level>ERROR|WARN|LOG|DEBUG|TRACE|NOISE)\s*:\s*(?<cat>\S+)\s+f:(?<frame>\d+)(?:,?\s*t:(?<t>\d+))?(?:,?\s*st:[^\s>]*)?(?:\s+at\s+(?<loc>.*?))?\s*>\s?(?<msg>.*)$")]
    private static partial Regex HeaderRegex();

    /// <summary>The mod name can contain parentheses: the lazy match stops at the "))." that closes it.</summary>
    [GeneratedRegex(@"Lua\((?:\(MOD:\s*(?<mod>.*?)\)|Vanilla)\)\.(?<func>[^\s(>]+)(?:\((?<file>[^():\s]+):(?<line>\d+)\))?")]
    private static partial Regex FrameRegex();

    /// <summary>The end of "Lua((MOD:name)).file.lua" after the game dropped the name up to its last ".".</summary>
    [GeneratedRegex(@"^(?<mod>[^.()]+?)\)\)\.(?<func>[^\s(>]+)(?:\((?<file>[^():\s]+):(?<line>\d+)\))?$")]
    private static partial Regex CutFrameRegex();

    [GeneratedRegex(@"^[a-z][\w$.]*\.[A-Z][\w$]*(?:Exception|Error)\b")]
    private static partial Regex ExceptionRegex();

    [GeneratedRegex(@"^(?<loc>.+?)>\s(?<msg>Exception thrown\b.*)$")]
    private static partial Regex ThrownRegex();

    [GeneratedRegex(@"Exception thrown\s+(?<ex>[a-z][\w$.]*\.[A-Z][\w$]*(?:Exception|Error)\b.*)$")]
    private static partial Regex ExceptionInMessageRegex();

    /// <summary>The first line of Throwable.printStackTrace(), at the start of the line.</summary>
    [GeneratedRegex(@"^(?:Exception in thread ""[^""]*""\s+)?(?<ex>[a-z][\w$.]*\.[A-Z][\w$]*(?:Exception|Error)\b.*)$")]
    private static partial Regex RawExceptionRegex();

    /// <summary>The lines of Throwable.printStackTrace() after the first: "\tat ...", "Caused by: ...", "\t... 5 more".</summary>
    [GeneratedRegex(@"^(?:\s|Caused by:)")]
    private static partial Regex TraceLineRegex();

    [GeneratedRegex(@"^\d{2}-\d{2}-\d{4} \d{2}:\d{2}:\d{2}\.?$")]
    private static partial Regex StartupRegex();

    [GeneratedRegex(@"\d+")]
    private static partial Regex NumberRegex();
}
