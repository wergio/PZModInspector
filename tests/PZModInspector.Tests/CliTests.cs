using System.Text.Json;
using PZModInspector.Cli;
using PZModInspector.Core;
using PZModInspector.Core.Model;
using PZModInspector.Core.Settings;
using PZModInspector.Core.Updates;
using PZModInspector.Core.Workshop;

namespace PZModInspector.Tests;

/// <summary>PZModInspectorCLI on a fake Zomboid folder. Nothing goes to Steam: a fake client answers for the Workshop.</summary>
public class CliTests
{
    [Fact]
    public void Options_go_anywhere_and_free_words_make_one_argument()
    {
        var args = CliArgs.Parse(["--json", "mod", "Car", "Pack", "--source", "Sandbox/Test"]);

        Assert.Equal("mod", args.Command);
        Assert.Equal("Car Pack", args.Text);
        Assert.True(args.Json);
        Assert.Equal("Sandbox/Test", args.Source);
        Assert.Throws<CliUsageException>(() => CliArgs.Parse(["report", "--nope"]));
        Assert.Throws<CliUsageException>(() => CliArgs.Parse(["dance"]));
    }

    [Fact]
    public async Task Version_is_the_one_of_the_build_without_the_commit()
    {
        using var tree = Tree();
        var (code, output, _) = await Run(tree, "--version");

        Assert.Equal(0, code);
        // 1.1.0 from Directory.Build.props, or the version of the release tag (1.2.0-beta.1): never "+commit".
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", AppInfo.Version);
        Assert.Equal($"PZModInspectorCLI {AppInfo.Version}", output.Trim());
    }

    [Fact]
    public async Task Mod_shows_problems_and_the_files_other_mods_replace()
    {
        using var tree = Tree();
        var (code, output, _) = await Run(tree, "mod", "pack");

        Assert.Equal(0, code);
        Assert.Contains("Car Pack [Pack] · OK", output);
        Assert.Contains("media/lua/server/tuning.lua  ← Vehicle Core [Core] (#1)", output);
    }

    [Fact]
    public async Task File_says_which_copy_the_game_uses()
    {
        using var tree = Tree();
        var (code, output, _) = await Run(tree, "file", "TUNING.lua");

        Assert.Equal(0, code);
        Assert.Contains("1 files match", output);
        Assert.Contains("→ #2 Car Pack [Pack]", output);
        Assert.Contains("  #1 Vehicle Core [Core]", output);
    }

    [Fact]
    public async Task Log_links_the_error_to_the_mod()
    {
        using var tree = Tree();
        var log = Path.Combine(tree.Root, "console.txt");
        File.WriteAllLines(log,
        [
            "ERROR: General      f:9> Lua((MOD: Car Pack)).Protection> Exception thrown",
            "\tjava.lang.RuntimeException: Object tried to call nil in Protection",
            "\t\tLua((MOD: Car Pack)).Protection(tuning.lua:7)",
        ]);
        var (code, output, _) = await Run(tree, "log", log);

        Assert.Equal(0, code);
        Assert.Contains("Linked to mods (1)", output);
        Assert.Contains("Mod: Car Pack [Pack] (#2)", output);
        Assert.Contains("java.lang.RuntimeException", output);
    }

    [Fact]
    public async Task Json_output_is_valid_and_unknown_mods_exit_with_1()
    {
        using var tree = Tree();
        var (code, output, _) = await Run(tree, "report", "--json");
        Assert.Equal(0, code);
        using var json = JsonDocument.Parse(output);
        Assert.Equal(2, json.RootElement.GetProperty("Loaded").GetInt32());

        var (missing, _, error) = await Run(tree, "mod", "Nothing");
        Assert.Equal(1, missing);
        Assert.Contains("No installed mod matches", error);
    }

    [Fact]
    public async Task Without_the_Web_API_key_only_the_usage_runs()
    {
        using var tree = Tree();
        var (code, _, error) = await Run(tree, apiKey: null, client: null, "report");
        Assert.Equal(3, code);
        Assert.Contains("No Steam Web API key is set", error);
        Assert.Contains("Settings", error);

        var host = new CliHost(new AppSettings(), Path.Combine(tree.Root, "cache.json"), () => tree.Environment());
        using var output = new StringWriter();
        using var usageError = new StringWriter();
        Assert.Equal(0, await PZModInspector.Cli.Cli.RunAsync([], output, usageError, host));
        Assert.Contains("Usage: PZModInspectorCLI", output.ToString());
        Assert.Contains("No Steam Web API key is set", usageError.ToString());
    }

    [Fact]
    public async Task Each_command_first_updates_the_old_Workshop_data_like_the_window()
    {
        using var tree = Tree();
        var client = new FakeWorkshopClient();

        var (code, _, error) = await Run(tree, ApiKey, client, "mods");
        Assert.Equal(0, code);
        Assert.Equal("", error);
        var (ids, key) = Assert.Single(client.Requests);
        Assert.Equal(new ulong[] { 10, 11 }, ids.Order());
        Assert.Equal(ApiKey, key);

        // Less than an hour later the cache is enough; "refresh --force" asks again.
        await Run(tree, ApiKey, client, "report");
        Assert.Single(client.Requests);
        Assert.Equal(0, (await Run(tree, ApiKey, client, "refresh", "--force")).Code);
        Assert.Equal(2, client.Requests.Count);
    }

    [Fact]
    public async Task Steam_unreachable_is_said_on_the_error_output_and_the_command_runs_anyway()
    {
        using var tree = Tree();
        var (code, output, error) = await Run(tree, ApiKey, new FakeWorkshopClient { Offline = true }, "report", "--json");

        Assert.Equal(0, code);
        using var json = JsonDocument.Parse(output);
        Assert.Contains("Workshop unreachable", error);
    }

    [Fact]
    public async Task A_new_version_is_said_on_the_error_output_even_when_the_command_fails()
    {
        using var tree = Tree();
        var updates = new UpdateChecker(Path.Combine(tree.Root, "update-check.json"), new FakeGitHub { Tag = "v999.0.0" });
        var host = new CliHost(new AppSettings { SteamApiKey = ApiKey }, Path.Combine(tree.Root, "cache.json"),
            () => tree.Environment(), () => new FakeWorkshopClient(), updates);

        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, await PZModInspector.Cli.Cli.RunAsync(["report", "--json", "--source", "Sandbox/Test"], output, error, host));
        using var json = JsonDocument.Parse(output.ToString());
        Assert.Contains("999.0.0", error.ToString());
        Assert.Contains(UpdateChecker.DownloadPage, error.ToString());

        using var failed = new StringWriter();
        var noGame = host with { Environment = () => throw new IOException("no game") };
        Assert.Equal(2, await PZModInspector.Cli.Cli.RunAsync(["report"], TextWriter.Null, failed, noGame));
        Assert.Contains("999.0.0", failed.ToString());

        using var off = new StringWriter();
        host.Settings.CheckForUpdates = false;
        await PZModInspector.Cli.Cli.RunAsync(["version"], TextWriter.Null, off, host);
        Assert.Equal("", off.ToString());
    }

    /// <summary>Core and Pack both have tuning.lua: Pack is loaded second, so its copy wins.</summary>
    private static TestTree Tree()
    {
        var tree = new TestTree();
        var core = tree.WorkshopMod(10, "Core", "42", "id=Core", "name=Vehicle Core");
        var pack = tree.WorkshopMod(11, "Pack", "42", "id=Pack", "name= Car Pack");
        tree.File("42/media/lua/server/tuning.lua", core, "Tuning = { core = true }");
        tree.File("42/media/lua/server/tuning.lua", pack, "Tuning = { pack = true }");
        tree.ModsFile("Saves/Sandbox/Test/mods.txt", "Core", "Pack");
        return tree;
    }

    private const string ApiKey = "0123456789ABCDEF0123456789ABCDEF";

    private static Task<(int Code, string Output, string Error)> Run(TestTree tree, params string[] args) =>
        Run(tree, ApiKey, new FakeWorkshopClient(), args);

    private static async Task<(int Code, string Output, string Error)> Run(TestTree tree, string? apiKey, IWorkshopClient? client, params string[] args)
    {
        // Italian in the settings: PZModInspectorCLI speaks English anyway.
        var settings = new AppSettings { Language = "it", SteamApiKey = apiKey };
        var host = new CliHost(settings, Path.Combine(tree.Root, "cache.json"), () => tree.Environment(), client is null ? null : () => client);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await PZModInspector.Cli.Cli.RunAsync([.. args, "--source", "Sandbox/Test"], output, error, host);
        return (code, output.ToString(), error.ToString());
    }

    /// <summary>Answers for every item asked, or fails like Steam out of reach.</summary>
    private sealed class FakeWorkshopClient : IWorkshopClient
    {
        public bool Offline { get; init; }
        public List<(ulong[] Ids, string? Key)> Requests { get; } = [];

        public Task<IReadOnlyList<WorkshopItemDetails>> GetDetailsAsync(IReadOnlyCollection<ulong> ids, string? apiKey, CancellationToken cancellationToken)
        {
            Requests.Add((ids.ToArray(), apiKey));
            if (Offline)
                throw new HttpRequestException("No such host is known.");
            return Task.FromResult<IReadOnlyList<WorkshopItemDetails>>(ids.Select(id => new WorkshopItemDetails
            {
                Id = id,
                Result = 1,
                Title = $"Item {id}",
                FetchedAtUtc = DateTimeOffset.UtcNow,
                Children = [],
            }).ToList());
        }
    }
}
