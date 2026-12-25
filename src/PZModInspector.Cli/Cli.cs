using PZModInspector.Core;
using PZModInspector.Core.Environment;
using PZModInspector.Core.Localization;
using PZModInspector.Core.Settings;
using PZModInspector.Core.Updates;

namespace PZModInspector.Cli;

/// <summary>
/// PZModInspectorCLI: the analysis of PZ Mod Inspector from the command line, for a terminal or for Claude. English only, whatever the
/// language of the program. Read only on the game's files. It needs the Steam Web API key of the program's Settings: each
/// command first updates the Workshop data older than an hour, as the window does.
/// </summary>
public static class Cli
{
    private static readonly string Usage = $"""
        PZModInspectorCLI {AppInfo.Version}: the analyses of PZ Mod Inspector from the command line.
        It reads the mods and the game's files read only. Like the program, each command first asks Steam
        for the Workshop data older than an hour, with the Steam Web API key set in the program's Settings:
        without the key the commands do not run.

        Usage: PZModInspectorCLI <command> [arguments] [options]

        Commands
          report                     summary and problems of the mod list (--info: notes too)
          mods                       the mods of the list in load order
          mod <id|Workshop id|name>  everything about a mod: data, dependencies, problems, overwritten files (--files)
          file <name|path>           which mods have a file and which copy the game uses; * and ? allowed (--all)
          overwritten                files a mod loaded later overwrites, by pair of mods
                                     (--lua, --text, --binary, --mod <mod>, --files; "conflicts" works too)
          log [file]                 errors and warnings of console.txt, grouped and linked to the mods (--errors, --mods)
          sources                    the mod lists: default.txt and the saves
          env                        paths found, game version, ignored folders
          refresh                    asks Steam for the Workshop data now (--force: data less than an hour old too)
          version                    the version of PZModInspectorCLI (also --version)

        Options
          --source <list>   default, latest, Mode/Save or just the save name
                            (without: the list opened last in the program)
          --json            result as JSON
        """;

    private const string NoApiKey = """
        No Steam Web API key is set: PZModInspectorCLI needs it.
        Without it the Workshop data lacks the dependencies ("Required items") and the analysis would be incomplete.
        Open PZ Mod Inspector, go to Settings, enter your Steam Web API key (free at https://steamcommunity.com/dev/apikey)
        and save; then run PZModInspectorCLI again.
        """;

    /// <returns>
    /// 0 done, 1 wrong command line or nothing found, 2 the files or Steam could not be read, 3 no Steam Web API key in the
    /// program's Settings.
    /// </returns>
    public static async Task<int> RunAsync(IReadOnlyList<string> args, TextWriter output, TextWriter error, CliHost? host = null)
    {
        // The texts shared with the window (problems, labels) come from its English strings.
        Loc.Instance.SetLanguage("en");
        host ??= CliHost.Default();
        // Asked while the command runs and said at the end, whatever its outcome: also when the game is not recognised,
        // which a new version may solve. On the error output, so --json stays valid.
        var newVersion = host.Settings.CheckForUpdates && host.Updates is { } updates
            ? updates.FindNewerVersionAsync()
            : Task.FromResult<string?>(null);
        try
        {
            return await RunCommandAsync(args, output, error, host);
        }
        finally
        {
            if (await newVersion is { } version)
            {
                error.WriteLine();
                error.WriteLine($"A new version of PZ Mod Inspector is available: {version} (this is {AppInfo.Version}). Download: {UpdateChecker.DownloadPage}");
            }
        }
    }

    private static async Task<int> RunCommandAsync(IReadOnlyList<string> args, TextWriter output, TextWriter error, CliHost host)
    {
        try
        {
            var parsed = CliArgs.Parse(args);
            // Without the key only the usage and the version: they analyse nothing.
            var hasApiKey = host.Settings.SteamApiKey is not null;
            if (parsed.Command == "help")
            {
                output.WriteLine(Usage);
                if (!hasApiKey)
                {
                    error.WriteLine();
                    error.WriteLine(NoApiKey);
                }
                return 0;
            }
            if (parsed.Command == "version")
            {
                output.WriteLine($"PZModInspectorCLI {AppInfo.Version}");
                return 0;
            }
            if (!hasApiKey)
            {
                error.WriteLine(NoApiKey);
                return 3;
            }

            Session session;
            try
            {
                session = Session.Open(host, parsed.Source);
            }
            catch (GameCheckException ex)
            {
                // Like the window: without the installed game and its version (42 or later) nothing would be right.
                error.WriteLine(Text.GameProblem(ex.Environment));
                if (host.Settings.SteamDirectory is { } steam)
                    error.WriteLine(Loc.Instance.Format("Startup.CustomSteam", steam, AppSettings.SettingsPath));
                return 2;
            }
            using var _ = session;
            // Like the window: the Workshop data older than an hour first. "refresh" does it itself, with --force too.
            // What went wrong goes to the error output, so --json stays valid; the cache is used anyway.
            if (parsed.Command != "refresh")
            {
                var workshop = session.Inspector.Workshop;
                if (!await session.RefreshWorkshopAsync(force: false))
                {
                    var last = workshop.LastDetailsFetch is null ? Loc.Instance["Status.Never"] : Text.Date(workshop.LastDetailsFetch);
                    error.WriteLine(Loc.Instance.Format("Status.WorkshopOffline", last) + $" ({workshop.LastError})");
                }
                if (workshop.ApiKeyRejected)
                    error.WriteLine(Loc.Instance["Status.ApiKeyRejected"]);
            }
            var commands = new Commands(session, parsed, output);
            return parsed.Command switch
            {
                "sources" => commands.Sources(),
                "env" => commands.Env(),
                "report" => commands.Report(),
                "mods" => commands.ModList(),
                "mod" => commands.ModDetails(),
                "file" => commands.FindFile(),
                "overwritten" or "conflicts" => commands.Overwritten(),
                "log" => commands.Log(),
                "refresh" => await commands.RefreshAsync(),
                _ => throw new CliUsageException($"Unknown command: {parsed.Command}. See PZModInspectorCLI help."),
            };
        }
        catch (CliUsageException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error.WriteLine(ex.Message);
            return 2;
        }
    }
}
