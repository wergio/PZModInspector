using PZModInspector.Core.Analysis;
using PZModInspector.Core.Environment;
using PZModInspector.Core.Localization;
using PZModInspector.Core.Model;
using PZModInspector.Core.Mods;
using PZModInspector.Core.Settings;
using PZModInspector.Core.Updates;
using PZModInspector.Core.Workshop;

namespace PZModInspector.Cli;

/// <summary>Where PZModInspectorCLI takes settings, cache and folders from: the program's own by default, fake ones in tests.</summary>
/// <param name="Environment">Null: detected like the window does, with the paths of the Settings.</param>
/// <param name="OnlineClient">Asks Steam for the Workshop data; null: the real Steam Web API.</param>
/// <param name="Updates">Looks for a new version of the program; null: no check.</param>
public sealed record CliHost(AppSettings Settings, string WorkshopCachePath, Func<PzEnvironment>? Environment = null,
    Func<IWorkshopClient>? OnlineClient = null, UpdateChecker? Updates = null)
{
    public static CliHost Default() => new(AppSettings.Load(), AppSettings.WorkshopCachePath,
        Updates: new UpdateChecker(AppSettings.UpdateCheckPath));
}

/// <summary>The mods on disk, the chosen mod list and its analysis, computed the first time a command needs them.</summary>
internal sealed class Session : IDisposable
{
    private readonly IWorkshopClient _client;
    private InspectionResult? _result;
    private FileIndex? _files;

    private Session(CliHost host, Inspector inspector, ModListSource source, IWorkshopClient client)
    {
        Host = host;
        Inspector = inspector;
        Source = source;
        _client = client;
    }

    public CliHost Host { get; }
    public Inspector Inspector { get; }
    public ModListSource Source { get; }
    public PzEnvironment Environment => Inspector.Environment;
    public ModCatalog Catalog => Inspector.Catalog;

    public InspectionResult Result
    {
        get
        {
            Analyze();
            return _result!;
        }
    }

    /// <summary>Every file of the loaded mods, to say which copy the game uses.</summary>
    public FileIndex Files
    {
        get
        {
            Analyze();
            return _files!;
        }
    }

    public static Session Open(CliHost host, string? sourceKey)
    {
        var client = host.OnlineClient?.Invoke() ?? new SteamWorkshopClient();
        try
        {
            var workshop = new WorkshopService(client, host.WorkshopCachePath);
            var env = host.Environment?.Invoke() ?? EnvironmentDetector.Detect(host.Settings.ToOverrides());
            var inspector = Inspector.Load(env, workshop);
            return new Session(host, inspector, PickSource(inspector.Sources, sourceKey, host.Settings.LastSource), client);
        }
        catch
        {
            (client as IDisposable)?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Like the window when it opens a list: Steam is asked only for the items whose data is missing or older than an hour
    /// (<paramref name="force"/>: all of them). The analysis runs after, with the new data.
    /// </summary>
    /// <returns>False when Steam could not be reached: the cache is used and the analysis says the data may be old.</returns>
    public async Task<bool> RefreshWorkshopAsync(bool force)
    {
        var ok = await Inspector.Workshop.RefreshDetailsAsync(Inspector.AllWorkshopIds(), Host.Settings.SteamApiKey, force, CancellationToken.None);
        Inspector.WorkshopQueryFailed = !ok;
        return ok;
    }

    public void Dispose() => (_client as IDisposable)?.Dispose();

    public string NameOf(string id) => DetailRows.NameOf(Result, Catalog, id);

    /// <summary>"Name [id]", or just the id when the name is the same.</summary>
    public string Label(string id)
    {
        var name = NameOf(id).Trim();
        return name == id ? id : $"{name} [{id}]";
    }

    /// <summary>By id, by Workshop id or by part of the name or id; several matches are returned for the caller to list.</summary>
    public IReadOnlyList<ModEntry> FindEntries(string query)
    {
        var entries = Result.Entries;
        var exact = entries.Where(e => e.Id == query).ToList();
        if (exact.Count == 0)
            exact = entries.Where(e => e.Id.Equals(query, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 0 && ulong.TryParse(query, out var workshopId))
            exact = entries.Where(e => e.WorkshopId == workshopId).ToList();
        if (exact.Count > 0)
            return exact;
        return entries.Where(e => e.DisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                                  || e.Id.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void Analyze()
    {
        if (_result is not null)
            return;
        var input = Inspector.CreateInput(Source);
        var plan = ModAnalyzer.Plan(input);
        _files = FileIndex.Build(plan.Loaded);
        _result = ModAnalyzer.Analyze(input with { Conflicts = FileConflictAnalyzer.Analyze(_files) }, plan);
    }

    /// <summary>"default", "latest", "Mode/Save" or just the save name; without it, the list last used in the window.</summary>
    private static ModListSource PickSource(IReadOnlyList<ModListSource> sources, string? key, string? lastUsed)
    {
        if (key is null)
            return sources.FirstOrDefault(s => s.Key == lastUsed) ?? sources.FirstOrDefault(s => s.IsLatestSave) ?? sources[0];
        if (key.Equals("latest", StringComparison.OrdinalIgnoreCase))
            return sources.FirstOrDefault(s => s.IsLatestSave) ?? sources[0];
        var byKey = sources.FirstOrDefault(s => s.Key.Equals(key.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase));
        var byName = sources.Where(s => string.Equals(s.SaveName, key, StringComparison.OrdinalIgnoreCase)).ToList();
        return byKey ?? (byName.Count == 1 ? byName[0] : null)
               ?? throw new CliUsageException($"Mod list not found: {key}. Available: {string.Join(", ", sources.Select(s => s.Key))}");
    }
}
