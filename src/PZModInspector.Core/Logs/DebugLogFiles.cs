using System.Globalization;
using System.Text.RegularExpressions;

namespace PZModInspector.Core.Logs;

/// <summary>A DebugLog of Zomboid\Logs: the game session started at <see cref="Started"/> and last wrote at <see cref="LastWrite"/>.</summary>
/// <param name="IsServer">DebugLog-server.txt: the server of a hosted or co-op game.</param>
/// <param name="IsLatest">Still in Zomboid\Logs, not moved to a logs_ folder: the last session (or the one running).</param>
public sealed record DebugLogFile(string Path, DateTime Started, DateTime LastWrite, long Size, bool IsServer, bool IsLatest);

/// <summary>
/// The DebugLogs of Build 42. At startup the game moves the files left in Zomboid\Logs to logs_&lt;last write of the first
/// one&gt; (LoggerManager.backupOldLogFiles): logs_yyyy-MM-dd in the first 42.x releases, logs_yyyy-MM-dd_HH-mm now. Build 41
/// used logs_dd-MM and dd-MM-yy_HH-mm-ss_DebugLog.txt; a logs_yyyy-MM-dd folder can still hold those when the game had not
/// been started since, so the file name decides.
/// </summary>
public static partial class DebugLogFiles
{
    /// <summary>The DebugLogs in Zomboid\Logs and its Build 42 logs_ folders, newest first.</summary>
    public static List<DebugLogFile> Find(string zomboidDirectory)
    {
        var logs = Path.Combine(zomboidDirectory, "Logs");
        var found = new List<DebugLogFile>();
        if (!Directory.Exists(logs))
            return found;
        try
        {
            var root = new DirectoryInfo(logs);
            Add(root, latest: true, found);
            foreach (var folder in root.EnumerateDirectories("logs_*").Where(d => FolderRegex().IsMatch(d.Name)))
                Add(folder, latest: false, found);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // What was read so far is still good.
        }
        return found.OrderByDescending(f => f.Started).ThenByDescending(f => f.LastWrite).ToList();
    }

    private static void Add(DirectoryInfo folder, bool latest, List<DebugLogFile> found)
    {
        foreach (var file in folder.EnumerateFiles("*DebugLog*.txt"))
        {
            // The name starts with the game start (ZomboidFileSystem.getStartupTimeStamp), then an optional prefix.
            if (NameRegex().Match(file.Name) is not { Success: true } m
                || !DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd_HH-mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var started))
                continue;
            found.Add(new DebugLogFile(file.FullName, started, file.LastWriteTime, file.Length, m.Groups[2].Success, latest));
        }
    }

    [GeneratedRegex(@"^logs_\d{4}-\d{2}-\d{2}(_\d{2}-\d{2})?$")]
    private static partial Regex FolderRegex();

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2}_\d{2}-\d{2})_(?:.+_)?DebugLog(-server)?\.txt$", RegexOptions.IgnoreCase)]
    private static partial Regex NameRegex();
}
