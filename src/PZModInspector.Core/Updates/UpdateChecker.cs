using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PZModInspector.Core.Updates;

/// <summary>
/// Says whether GitHub has a release newer than this program. GitHub is asked at most once a day and the answer is kept in
/// a file, so a known new version is reported at every start until it is installed. The window and the command line share
/// the file; it is not part of settings.json, which the window rewrites when it closes.
/// </summary>
/// <param name="statePath">Where the last answer is kept.</param>
/// <param name="handler">Null: the real network.</param>
/// <param name="currentVersion">Null: the version of this program.</param>
public sealed class UpdateChecker(string statePath, HttpMessageHandler? handler = null, TimeProvider? clock = null, string? currentVersion = null)
{
    /// <summary>The page of the latest release, for the browser. Fixed: no address received from the network is ever opened.</summary>
    public const string DownloadPage = "https://github.com/wergio/PZModInspector/releases/latest";

    /// <summary>The latest release that is neither a draft nor a pre-release; it needs no account.</summary>
    private const string LatestReleaseUrl = "https://api.github.com/repos/wergio/PZModInspector/releases/latest";

    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);
    /// <summary>After a failure: soon enough not to miss a version, without slowing down every start when offline.</summary>
    private static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);
    /// <summary>The program waits for the answer before it opens.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly string _currentVersion = currentVersion ?? AppInfo.Version;

    /// <returns>
    /// The newer version ("1.2.0"), or null when there is none or it is not known. Never throws for the network or the
    /// file: a failed check must not stop the program.
    /// </returns>
    public async Task<string?> FindNewerVersionAsync(CancellationToken cancellationToken = default)
    {
        var state = LoadState();
        var now = _clock.GetUtcNow();
        // A date too far ahead comes from a clock that was wrong: it would stop the checks.
        if (state is null || now >= state.NextCheckUtc || state.NextCheckUtc > now + Interval)
        {
            var latest = await AskGitHubAsync(cancellationToken).ConfigureAwait(false);
            state = latest is null
                ? new State(now + RetryInterval, state?.LatestVersion)
                : new State(now + Interval, latest);
            SaveState(state);
        }
        return IsNewer(state.LatestVersion, _currentVersion) ? state.LatestVersion : null;
    }

    /// <summary>Versions as in the release tags: X.Y.Z, with a suffix for a pre-release, which comes before its X.Y.Z.</summary>
    internal static bool IsNewer(string? latest, string current)
    {
        if (!TryParse(latest, out var latestNumber, out var latestIsPreRelease) || !TryParse(current, out var currentNumber, out var currentIsPreRelease))
            return false;
        return latestNumber > currentNumber || (latestNumber == currentNumber && currentIsPreRelease && !latestIsPreRelease);
    }

    private static bool TryParse(string? text, out Version number, out bool isPreRelease)
    {
        var parts = (text ?? "").Split('-', 2);
        isPreRelease = parts.Length == 2;
        return Version.TryParse(parts[0], out number!);
    }

    private async Task<string?> AskGitHubAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var http = new HttpClient(handler ?? new HttpClientHandler(), disposeHandler: handler is null) { Timeout = Timeout };
            // GitHub refuses requests without a user agent.
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PZModInspector");
            var release = await http.GetFromJsonAsync<Release>(LatestReleaseUrl, cancellationToken).ConfigureAwait(false);
            var version = release?.TagName?.TrimStart('v');
            return TryParse(version, out _, out _) ? version : null;
        }
        catch (Exception)
        {
            // Offline, too slow, blocked, an answer that is not the expected one: whatever it is, the program opens anyway.
            return null;
        }
    }

    private State? LoadState()
    {
        try
        {
            return File.Exists(statePath) ? JsonSerializer.Deserialize<State>(File.ReadAllText(statePath)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void SaveState(State state)
    {
        try
        {
            if (Path.GetDirectoryName(statePath) is { Length: > 0 } folder)
                Directory.CreateDirectory(folder);
            File.WriteAllText(statePath, JsonSerializer.Serialize(state));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed record State(DateTimeOffset NextCheckUtc, string? LatestVersion);

    /// <summary>The only field needed of GitHub's answer.</summary>
    private sealed record Release([property: JsonPropertyName("tag_name")] string? TagName);
}
