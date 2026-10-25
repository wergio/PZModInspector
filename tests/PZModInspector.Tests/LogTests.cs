using PZModInspector.Core.Logs;
using PZModInspector.Core.Mods;
using PZModInspector.Core.Localization;

namespace PZModInspector.Tests;

public class ConsoleLogParserTests
{
    // Shapes copied from a real console.txt of build 42.21.
    private static readonly string[] Lines =
    [
        "LOG  : General      f:0> loading 9306 zones from map_zone.bin",
        "ERROR: General      f:0 at ImportedSkeleton.collectBoneFrames  > Could not find bone index for node name: \"Bip01_Root\"",
        "ERROR: General      f:3 at ImportedSkeleton.collectBoneFrames  > Could not find bone index for node name: \"Bip01_Root\"",
        "WARN : Lua          f:0 at Lua((MOD: Car Pack (read the FAQ))).Tuning.lua> require(\"Car_Stuffs\") failed",
        "ERROR: General      f:1514 at KahluaThread.flushErrorMessage      > dumping Lua stack trace",
        "-----------------------------------------",
        "STACK TRACE",
        "-----------------------------------------",
        "\tLua((MOD: Car Pack (read the FAQ))).Protection(SVUC_ATATuning2.lua:227)",
        "ERROR: General      f:1514> Lua((MOD: Car Pack (read the FAQ))).Protection> Exception thrown",
        "\tjava.lang.RuntimeException: Object tried to call nil in Protection at KahluaUtil.fail(KahluaUtil.java:100).",
        "\tStack trace:",
        "\t\tse.krka.kahlua.vm.KahluaUtil.fail(KahluaUtil.java:100)",
        "\t\tLua((MOD: Car Pack (read the FAQ))).Protection(SVUC_ATATuning2.lua:227)",
        "WARN : Lua          f:0 at 15+/MP] Bicycle!)).PartAttachmentService.lua> require(\"Bicycle/BicycleContainerManager\") failed",
        "LOG  : Lua          f:1> :	[ConeVisionOutline] serving local player 0",
    ];

    [Fact]
    public void Reads_errors_and_warnings_with_their_stack_traces()
    {
        var entries = ConsoleLogParser.Parse(Lines);

        Assert.Equal(6, entries.Count);
        Assert.Equal(2, entries[0].LineNumber);
        Assert.Equal("ImportedSkeleton.collectBoneFrames", entries[0].Location);
        Assert.Equal(LogSeverity.Warning, entries[2].Severity);

        var dump = entries[3];
        Assert.Equal(1514, dump.Frame);
        Assert.Equal(4, dump.Details.Count);
        var frame = Assert.Single(dump.LuaFrames);
        Assert.Equal(new LuaFrame("Car Pack (read the FAQ)", "Protection", "SVUC_ATATuning2.lua", 227), frame);

        var thrown = entries[4];
        // DebugLogStream.printException puts the caller in the message.
        Assert.Equal("Lua((MOD: Car Pack (read the FAQ))).Protection", thrown.Location);
        Assert.Equal("Exception thrown", thrown.Message);
        Assert.StartsWith("java.lang.RuntimeException: Object tried to call nil", thrown.Exception);
        // The frame of the message (no file) and the one of the trace (with file) are the same call.
        Assert.Equal("SVUC_ATATuning2.lua", Assert.Single(thrown.LuaFrames).File);
    }

    [Fact]
    public void Require_warnings_give_the_file_and_cut_names_are_kept_as_ends()
    {
        var entries = ConsoleLogParser.Parse(Lines);

        Assert.Equal(new LuaFrame("Car Pack (read the FAQ)", "Tuning.lua", "Tuning.lua", null), Assert.Single(entries[2].LuaFrames));
        var cut = Assert.Single(entries[5].LuaFrames);
        Assert.Equal("15+/MP] Bicycle!", cut.ModName);
        Assert.True(cut.ModNameIsEnd);
        Assert.Equal("PartAttachmentService.lua", cut.File);
    }

    [Fact]
    public void Logs_of_the_Logs_folder_with_the_time_first_are_read_too()
    {
        // Zomboid\Logs\<date>_DebugLog.txt: the time before each header, not before the stack trace.
        var entries = ConsoleLogParser.Parse(
        [
            "[18-10-26 12:39:19.208] LOG  : General      f:0> 18-10-2026 12:39:19.",
            "[18-10-26 12:43:47.340] ERROR: General      f:2403 at KahluaThread.flushErrorMessage      > dumping Lua stack trace",
            "-----------------------------------------",
            "\tLua((MOD: Car Pack)).Protection(SVUC_ATATuning2.lua:227).",
            "[18-10-26 12:43:47.341] WARN : Lua          f:0 at Lua((MOD: Car Pack)).Tuning.lua> require(\"Car_Stuffs\") failed.",
        ]);

        Assert.Equal(2, entries.Count);
        Assert.Equal(2, entries[0].LineNumber);
        Assert.Equal(2403, entries[0].Frame);
        Assert.Equal("KahluaThread.flushErrorMessage", entries[0].Location);
        Assert.Equal(new LuaFrame("Car Pack", "Protection", "SVUC_ATATuning2.lua", 227), Assert.Single(entries[0].LuaFrames));
        Assert.Equal(LogSeverity.Warning, entries[1].Severity);
        Assert.Equal("require(\"Car_Stuffs\") failed.", entries[1].Message);
    }

    [Fact]
    public void Entries_that_differ_only_by_numbers_are_grouped()
    {
        var groups = ConsoleLogParser.Group(ConsoleLogParser.Parse(Lines));

        Assert.Equal(5, groups.Count);
        Assert.Equal(2, groups[0].Count);
        Assert.Equal(2, groups[0].First.LineNumber);
        Assert.Equal(3, groups[0].LastLineNumber);
        Assert.Equal([2, 3], groups[0].LineNumbers);
    }

    [Fact]
    public void Server_time_and_time_ms_after_the_frame_do_not_hide_the_entry()
    {
        // Multiplayer adds "st:" (DebugLog.formatLogStringForConsole); B41 wrote ", t:".
        var entries = ConsoleLogParser.Parse(
        [
            "ERROR: Network      f:172973 st:7,007,827,692> GameClient.mainLoopDealWithNetData> Exception thrown",
            "\tjava.lang.NullPointerException: Cannot invoke \"zombie.characters.IsoPlayer.getInventory()\" at ContainerID.findObject(ContainerID.java:434).",
            "\tStack trace:",
            "\t\tzombie.network.fields.ContainerID.findObject(ContainerID.java:434)",
            "WARN : Multiplayer  f:0 st:0 at ObjectModDataPacket.parse           > object is null",
            "ERROR: General      f:5 t:1761262457527 at IsoMetaGrid.load > invalid room metaID",
            "ERROR: General      f:5, t:1761262457527> old format",
        ]);

        Assert.Equal(4, entries.Count);
        Assert.Equal("GameClient.mainLoopDealWithNetData", entries[0].Location);
        Assert.StartsWith("java.lang.NullPointerException: Cannot invoke", entries[0].Exception);
        Assert.Equal(3, entries[0].Details.Count);
        Assert.Equal("ObjectModDataPacket.parse", entries[1].Location);
        Assert.Equal("IsoMetaGrid.load", entries[2].Location);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1761262457527), entries[2].Time?.Estimate);
        Assert.True(entries[2].Time!.IsExact);
        Assert.Equal("old format", entries[3].Message);
    }

    [Fact]
    public void Exceptions_in_warnings_and_stack_traces_without_header_are_found()
    {
        var entries = ConsoleLogParser.Parse(
        [
            "WARN : General      f:12> AdvancedAnimator$1.visitFileFailed> Exception thrown java.nio.file.NoSuchFileException: C:\\mods\\X\\media\\AnimSets at WindowsException.translateToIOException(null:-1).",
            "LOG  : General      f:40> loading",
            // e.printStackTrace(): straight to the console, not to the DebugLog.
            "Exception in thread \"Worker\" java.lang.IllegalStateException: broken",
            "\tat com.example.mod.Thing.run(Thing.java:10)",
            "Caused by: java.io.IOException: disk",
            "\t... 3 more",
            "some other output",
            "LOG  : General      f:41> done",
        ]);

        Assert.Equal(2, entries.Count);
        Assert.Equal("AdvancedAnimator$1.visitFileFailed", entries[0].Location);
        Assert.StartsWith("java.nio.file.NoSuchFileException: C:\\mods\\X\\media\\AnimSets", entries[0].Exception);

        var raw = entries[1];
        Assert.Equal(LogSeverity.Error, raw.Severity);
        Assert.Equal(ConsoleLogParser.JavaCategory, raw.Category);
        Assert.Equal(3, raw.LineNumber);
        Assert.Equal(40, raw.Frame);
        Assert.Equal("java.lang.IllegalStateException: broken", raw.Exception);
        // The trace ends at the first line that is not part of it.
        Assert.Equal(["at com.example.mod.Thing.run(Thing.java:10)", "Caused by: java.io.IOException: disk", "... 3 more"], raw.Details);
    }

    [Fact]
    public void Exception_thrown_is_followed_by_the_exception_in_the_description()
    {
        Assert.Equal("A.run > Exception thrown: java.lang.RuntimeException: x", LogEntry.Describe("A.run", "Exception thrown", "java.lang.RuntimeException: x"));
        Assert.Equal("A.run > failed", LogEntry.Describe("A.run", "failed", "java.lang.RuntimeException: x"));
    }

    [Fact]
    public void Logs_of_the_Logs_folder_give_exact_times()
    {
        var entries = ConsoleLogParser.Parse(["[24-10-26 01:24:17.527] WARN : General      f:50067 at SpriteConfig.initObjectInfo > Invalid."]);

        var time = Assert.Single(entries).Time!;
        Assert.True(time.IsExact);
        Assert.Equal(new DateTime(2026, 10, 24, 1, 24, 17, 527), time.Estimate!.Value.DateTime);
    }
}

public class LogTimelineTests
{
    [Fact]
    public void Console_txt_takes_the_times_from_the_DebugLog_of_the_same_session()
    {
        using var tree = new TestTree();
        var console = Path.Combine(tree.Zomboid, "console.txt");
        // console.txt still has lines the DebugLog lost when it started over (both files do it when they grow too big).
        File.WriteAllLines(console,
        [
            "LOG  : General      f:0> loading",
            "ERROR: General      f:0 at IsoMetaGrid.load > lost from the DebugLog",
            "LOG  : General      f:0> Distribution 1",
            "WARN : General      f:100 at SpriteConfig.initObjectInfo > Invalid SpriteConfig object!",
            "LOG  : Lua          f:150> :\tonly in the console",
            "ERROR: General      f:200> A.b> Exception thrown",
            "\tjava.lang.RuntimeException: x at A.b(A.java:1).",
            "java.lang.IllegalStateException: printed by e.printStackTrace()",
            "\tat com.example.Mod.run(Mod.java:3)",
            "LOG  : General      f:300> GameThread exited.",
        ]);
        var logs = Path.Combine(tree.Zomboid, "Logs");
        Directory.CreateDirectory(logs);
        var debugLog = Path.Combine(logs, "2026-10-24_00-46_DebugLog.txt");
        File.WriteAllLines(debugLog,
        [
            "[24-10-26 01:16:57.935] LOG  : General      f:0> Distribution 1.",
            "[24-10-26 01:24:17.000] WARN : General      f:100 at SpriteConfig.initObjectInfo > Invalid SpriteConfig object!.",
            "[24-10-26 01:24:18.000] ERROR: General      f:200> A.b> Exception thrown",
            "\tjava.lang.RuntimeException: x at A.b(A.java:1)..",
            "[24-10-26 01:24:20.000] LOG  : General      f:300> GameThread exited..",
        ]);
        // Of another session: never used.
        File.WriteAllLines(Path.Combine(logs, "2026-10-20_10-00_DebugLog.txt"), ["[20-10-26 10:00:00.000] LOG  : General      f:300> GameThread exited.."]);
        File.SetLastWriteTime(Path.Combine(logs, "2026-10-20_10-00_DebugLog.txt"), new DateTime(2026, 10, 20, 11, 0, 0));
        File.SetLastWriteTime(debugLog, new DateTime(2026, 10, 24, 1, 24, 20));
        File.SetLastWriteTime(console, new DateTime(2026, 10, 24, 1, 24, 21));

        var (entries, source) = ConsoleLogParser.ReadFile(console);

        Assert.Equal(debugLog, source);
        Assert.Equal(4, entries.Count);
        // Before the first line of the DebugLog: between the session start (its name) and that line.
        var lost = entries[0].Time!;
        Assert.False(lost.IsExact);
        Assert.Equal(new DateTime(2026, 10, 24, 0, 46, 0), lost.Earliest!.Value.DateTime);
        Assert.Equal(new DateTime(2026, 10, 24, 1, 16, 57, 935), lost.Latest!.Value.DateTime);
        Assert.Equal(new DateTime(2026, 10, 24, 1, 24, 17), Exact(entries[1]));
        Assert.Equal(new DateTime(2026, 10, 24, 1, 24, 18), Exact(entries[2]));
        // Not in the DebugLog: between the lines around it.
        var raw = entries[3];
        Assert.Equal(ConsoleLogParser.JavaCategory, raw.Category);
        Assert.Equal(new DateTime(2026, 10, 24, 1, 24, 18), raw.Time!.Earliest!.Value.DateTime);
        Assert.Equal(new DateTime(2026, 10, 24, 1, 24, 20), raw.Time.Latest!.Value.DateTime);
        Assert.Equal(new DateTime(2026, 10, 24, 1, 24, 18), raw.Time.Estimate!.Value.DateTime);
    }

    [Fact]
    public void Without_a_DebugLog_console_txt_has_no_times()
    {
        using var tree = new TestTree();
        var console = Path.Combine(tree.Zomboid, "console.txt");
        File.WriteAllLines(console, ["ERROR: General      f:0 at IsoMetaGrid.load > invalid room metaID"]);

        var (entries, source) = ConsoleLogParser.ReadFile(console);

        Assert.Null(source);
        Assert.Null(Assert.Single(entries).Time);
    }

    [Fact]
    public void Only_spans_of_time_get_a_tooltip_saying_why()
    {
        var start = new DateTimeOffset(2026, 10, 24, 0, 46, 0, TimeSpan.Zero);
        var wide = new LogTime(start, start.AddMinutes(30), start.AddMinutes(10));
        var narrow = new LogTime(start, start.AddSeconds(4), start.AddSeconds(1));

        Assert.Null(Text.LogTimeTip(LogTime.Exact(start), 0, true));
        Assert.Null(Text.LogTimeTip(narrow, 0, true));
        Assert.Null(Text.LogTimeTip(null, 0, true));
        var tip = Text.LogTimeTip(wide, 0, true)!;
        // f:0 adds the paragraph about no world running.
        Assert.Equal(4, tip.Split("\n\n").Length);
        Assert.Equal(3, Text.LogTimeTip(wide, 120, true)!.Split("\n\n").Length);
        Assert.NotNull(Text.LogTimeTip(new LogTime(null, start, null), 5, false));
    }

    private static DateTime Exact(LogEntry entry)
    {
        Assert.True(entry.Time!.IsExact);
        return entry.Time.Estimate!.Value.DateTime;
    }
}

public class LogAnalyzerTests
{
    [Fact]
    public void Links_errors_to_the_mod_and_to_the_copy_of_the_file_that_ran()
    {
        using var tree = new TestTree();
        var core = tree.WorkshopMod(10, "Core", "42", "id=Core", "name=Vehicle Core");
        var pack = tree.WorkshopMod(11, "Pack", "42", "id=Pack", "name=Car Pack (read the FAQ)");
        tree.File("42/media/lua/server/Tuning2/SVUC_ATATuning2.lua", core);
        tree.File("42/media/lua/server/Tuning2/SVUC_ATATuning2.lua", pack);
        var (plan, catalog, files) = Load(tree, "Core", "Pack");

        var findings = Analyze(plan, catalog, files, null,
            "ERROR: General      f:1514> Lua((MOD: Car Pack (read the FAQ))).Protection> Exception thrown",
            "\t\tLua((MOD: Car Pack (read the FAQ))).Protection(SVUC_ATATuning2.lua:227)");

        var finding = Assert.Single(findings);
        Assert.Equal(["Pack"], finding.ModIds);
        var file = Assert.Single(finding.Files);
        Assert.Equal("media/lua/server/tuning2/svuc_atatuning2.lua", file.RelativePath);
        Assert.Equal(["Core", "Pack"], file.Owners.Select(o => o.ModId));
        Assert.Equal("Pack", file.RunningModId);
    }

    [Fact]
    public void Cut_names_and_mod_folders_in_the_text_find_the_mod()
    {
        using var tree = new TestTree();
        var bike = tree.WorkshopMod(20, "Bicycle", "42", "id=BicycleMod", "name=[B42.15+/MP] Bicycle!");
        tree.WorkshopMod(21, "Other", "42", "id=Other", "name=Other");
        var (plan, catalog, files) = Load(tree, "BicycleMod", "Other");

        var findings = Analyze(plan, catalog, files, null,
            "WARN : Lua          f:0 at 15+/MP] Bicycle!)).PartAttachmentService.lua> require(\"Bicycle/X\") failed",
            $"ERROR: General      f:0 at Texture.load > cannot read {bike.Replace('\\', '/')}/42/media/textures/a.png");

        Assert.Equal(["BicycleMod"], findings[0].ModIds);
        Assert.Equal(["BicycleMod"], findings[1].ModIds);
    }

    [Fact]
    public void A_failed_require_says_whether_the_folder_was_not_loaded_yet_or_the_path_is_wrong()
    {
        using var tree = new TestTree();
        var mod = tree.WorkshopMod(30, "Bike", "42", "id=Bike", "name=Bike");
        tree.File("42/media/lua/server/Bicycle/BicycleContainerManager.lua", mod);
        var game = Path.Combine(tree.Root, "game");
        Directory.CreateDirectory(Path.Combine(game, "media", "lua", "shared", "TimedActions"));
        File.WriteAllText(Path.Combine(game, "media", "lua", "shared", "TimedActions", "ISBaseTimedAction.lua"), "x");
        var (plan, catalog, files) = Load(tree, "Bike");

        var findings = Analyze(plan, catalog, files, game,
            "WARN : Lua          f:0 at Lua((MOD:Bike)).A.lua> require(\"Bicycle/BicycleContainerManager\") failed",
            "WARN : Lua          f:0 at Lua((MOD:Bike)).A.lua> require(\"ISBaseTimedAction\") failed",
            "WARN : Lua          f:0 at Lua((MOD:Bike)).A.lua> require(\"Nowhere\") failed");

        var found = Assert.Single(findings[0].Require!.Found);
        Assert.Equal("media/lua/server/bicycle/bicyclecontainermanager.lua", found.RelativePath);
        Assert.Equal("Bike", Assert.Single(found.Owners).ModId);
        Assert.Empty(findings[1].Require!.Found);
        var sameName = Assert.Single(findings[1].Require!.SameName);
        Assert.Equal("media/lua/shared/timedactions/isbasetimedaction.lua", sameName.RelativePath);
        Assert.True(sameName.InGame);
        Assert.Empty(findings[2].Require!.Found);
        Assert.Empty(findings[2].Require!.SameName);
    }

    [Fact]
    public void File_index_finds_files_by_name_ignoring_case()
    {
        using var tree = new TestTree();
        var mod = tree.WorkshopMod(40, "M", "42", "id=M");
        tree.File("42/media/lua/client/Foo/Bar.lua", mod);
        tree.File("common/media/lua/shared/bar.lua", mod);
        var (_, _, files) = Load(tree, "M");

        Assert.Equal(["media/lua/client/foo/bar.lua", "media/lua/shared/bar.lua"], files.FindByName("BAR.lua").Order());
        Assert.Equal("M", Assert.Single(files.Owners("Media\\Lua\\Client\\Foo\\Bar.lua")).ModId);
    }

    private static (LoadPlan Plan, ModCatalog Catalog, FileIndex Files) Load(TestTree tree, params string[] listed)
    {
        var env = tree.Environment();
        var catalog = ModScanner.Scan(env, []);
        var plan = new LoadOrderResolver(catalog, env.GameVersion).Resolve(listed);
        return (plan, catalog, FileIndex.Build(plan.Loaded));
    }

    private static IReadOnlyList<LogFinding> Analyze(LoadPlan plan, ModCatalog catalog, FileIndex files, string? game, params string[] lines) =>
        LogAnalyzer.Analyze(ConsoleLogParser.Group(ConsoleLogParser.Parse(lines)), plan, catalog, files, game);
}

public class DebugLogFilesTests
{
    [Fact]
    public void Lists_only_the_Build_42_DebugLogs_newest_first()
    {
        using var tree = new TestTree();
        var logs = Path.Combine(tree.Zomboid, "Logs");
        string Write(string relative)
        {
            var path = Path.Combine(logs, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
            return path;
        }
        var latest = Write("2026-10-24_14-34_DebugLog.txt");
        Write("2026-10-24_14-34_client chat Bob.txt");
        var now = Write(@"logs_2026-10-24_01-16\2026-10-24_00-46_DebugLog.txt");
        var server = Write(@"logs_2026-10-24_01-16\2026-10-24_00-46_DebugLog-server.txt");
        var early42 = Write(@"logs_2024-12-22\2024-12-21_18-53_DebugLog.txt");
        // Build 41: its folders and its file names, also when a Build 42 folder took them.
        Write(@"logs_08-04\08-04-23_18-02-32_DebugLog.txt");
        Write(@"logs_2023-04-17\17-04-23_20-51-28_DebugLog.txt");
        File.SetLastWriteTime(now, new DateTime(2026, 10, 24, 1, 16, 0));
        File.SetLastWriteTime(server, new DateTime(2026, 10, 24, 1, 10, 0));

        var found = DebugLogFiles.Find(tree.Zomboid);

        Assert.Equal([latest, now, server, early42], found.Select(f => f.Path));
        Assert.True(found[0].IsLatest);
        Assert.False(found[^1].IsLatest);
        Assert.Equal(new DateTime(2026, 10, 24, 0, 46, 0), found.First(f => f.Path == now).Started);
        Assert.True(found.First(f => f.Path == server).IsServer);
    }

    [Fact]
    public void The_text_says_the_day_and_hours_of_the_session()
    {
        var started = new DateTime(2026, 10, 23, 23, 54, 0);
        var end = new DateTime(2026, 10, 24, 1, 16, 0);
        var log = new DebugLogFile("x", started, end, 5 * 1024 * 1024, false, true);
        var L = Loc.Instance;

        // Dates follow the Windows regional settings.
        var expected = L.Format("Log.Pick.Item", started.ToString("d", L.Culture), started.ToString("t", L.Culture),
            L.Format("Log.Pick.OtherDay", end.ToString("t", L.Culture), end.ToString("d", L.Culture)), Text.Size(log.Size)) + L["Log.Pick.Latest"];
        Assert.Equal(expected, Text.DebugLog(log));
    }
}
