# Changelog

## 1.2.0 - 2026-12-25

- New versions: at startup the program checks on GitHub, once a day at most, whether a newer version is out and asks
  whether to update, before anything else and at every start until it is installed. "Yes" opens the download page and
  closes the program. The check can be turned off in the settings.

## 1.1.1 - 2026-12-25

- Works with Project Zomboid 42.23: the program stopped at startup because it could not read the version of the game.
- The patch number of the game version now counts in the `versionMin` and `versionMax` of the mods, as in the game: a
  `versionMax` without patch, such as 42.23, includes every 42.23 patch.
- Renamed mods (`renamedFromId` in `mod.info`) are found by their old ID too, as in the game: in the mod
  list, among the requirements and incompatibilities of other mods, and in `PZModInspectorCLI mod`. A note tells when the
  list still has the old ID.

## 1.1.0 - 2026-10-25

- Console tab and `log` command: each error now shows when it happened. `console.txt` has no times, so they are taken
  from the game's own log in `Zomboid\Logs`; lines no longer there show an estimate or the time range they fall in, with a tooltip explaining why the exact time
  is not known.
- Console tab: a double click opens the log at the last time the error appears, in the text editor chosen in the
  settings (Notepad++, Visual Studio Code, Sublime Text, TextPad, Notepad3 and EmEditor jump to the line; other editors
  take custom arguments) or, without one, in a built-in viewer that steps through every occurrence. A double click on
  the Mod column still selects the mod.
- Console tab: "Choose log" lists the DebugLogs of the Build 42 sessions in `Zomboid\Logs`, newest first, by date and
  time of the session; "Choose log manually" still opens any file.
- Console tab: Java exceptions have their own type, "Exception", shown in red like the errors; a new "Only Java
  exceptions" filter shows only them, and "Only errors" now leaves them out. A long log path wraps instead of squeezing
  the summary next to it.
- Overwritten files and File search tabs: the "Replaces the one of" column lists one mod per line with its load order
  number, the last loaded first.
- `PZModInspectorCLI` needs the Steam Web API key set in the program's Settings: without it the commands stop with an
  error that says so (exit code 3); the help and `version` still run.
- `PZModInspectorCLI`: like the program, each command first updates the Workshop data older than an hour, so the
  dependencies are up to date without running `refresh`. If Steam cannot be reached the command runs on the cached data
  and says so on the error output.
- Errors and warnings from multiplayer sessions were missed, together with the Java exceptions in them: they are now read.
- Java exceptions reported in warnings, and stack traces printed without the game's header, are now detected.

## 1.0.0 - 2026-10-18

First release: a WPF program `PZModInspector` and the `PZModInspectorCLI` command line to check Project Zomboid mods (Build 42 and
later) without launching the game. It highlights problems with load order, dependencies and version compatibility,
files overwritten by other mods (with diff support), Workshop data from the Steam Web API, and analyzes the errors in
`console.txt`.
