"""Keeps a copy of the game files PZ Mod Inspector depends on, one zip per game build, to compare versions later.

Steam only has the current build: once the game updates, the old files are gone. The zips go to game-versions/, which git
ignores (the files belong to the game: never commit or publish them). The game folder is only read.

    python tools/backup_game_version.py            back up the installed build, if not there yet
    python tools/backup_game_version.py --list     list the builds already kept
"""
import argparse
import hashlib
import json
import re
import subprocess
import sys
import zipfile
from pathlib import Path

APP_ID = "108600"
STORE = Path(__file__).resolve().parent.parent / "game-versions"
# The game's own code in projectzomboid.jar; the rest is third-party libraries.
JAR_PREFIXES = ("zombie/", "tis/", "se/")
# Every Lua and script file; of the translations only English, the others are over 100 MB.
MEDIA = ("media/lua/**/*.lua", "media/lua/shared/Translate/EN/**/*", "media/scripts/**/*")
ROOT_FILES = ("*.json", "*.bat", "stdlib.lua")


def find_manifest():
    import winreg
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"Software\Valve\Steam") as key:
        steam = Path(winreg.QueryValueEx(key, "SteamPath")[0])
    text = (steam / "steamapps" / "libraryfolders.vdf").read_text("utf-8")
    libraries = [steam] + [Path(p.replace("\\\\", "\\")) for p in re.findall(r'"path"\s+"([^"]+)"', text)]
    for library in libraries:
        manifest = library / "steamapps" / f"appmanifest_{APP_ID}.acf"
        if manifest.exists():
            return manifest
    sys.exit("Project Zomboid not found in the Steam libraries.")


def value(manifest_text, key):
    match = re.search(rf'"{key}"\s+"([^"]*)"', manifest_text)
    return match.group(1) if match else None


def game_version(jar):
    """From the static initializer of zombie.core.Core. "unknown" is fine: the build id identifies the zip anyway."""
    try:
        code = subprocess.run(["javap", "-p", "-c", "-cp", str(jar), "zombie.core.Core"],
                              capture_output=True, text=True, timeout=60, check=True).stdout
    except (OSError, subprocess.SubprocessError):
        return "unknown"
    before = code.partition("static {};")[2].partition("// Field gameVersion:")[0]
    numbers = re.findall(r"(?:bipush|sipush)\s+(\d+)|iconst_(\d)", before.rpartition(": new ")[2])
    return ".".join(a or b for a, b in numbers) or "unknown"


def backup(manifest):
    text = manifest.read_text("utf-8")
    build = value(text, "buildid")
    if value(text, "StateFlags") != "4":
        sys.exit("Steam has not finished updating the game: try again later.")
    if existing := next(STORE.glob(f"*-build{build}.zip"), None):
        print(f"Already kept: {existing.name}")
        return
    game = manifest.parent / "common" / value(text, "installdir")
    jar = game / "projectzomboid.jar"
    version = game_version(jar)
    STORE.mkdir(exist_ok=True)
    target = STORE / f"{version}-build{build}.zip"
    partial = target.with_suffix(".partial")
    with zipfile.ZipFile(partial, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as out:
        classes = 0
        with zipfile.ZipFile(jar) as source:
            for info in source.infolist():
                if info.filename.startswith(JAR_PREFIXES) and not info.is_dir():
                    out.writestr("jar/" + info.filename, source.read(info))
                    classes += 1
        files = sorted({f for p in MEDIA + ROOT_FILES for f in game.glob(p) if f.is_file()})
        for file in files:
            out.write(file, "game/" + file.relative_to(game).as_posix())
        out.writestr("backup.json", json.dumps({
            "version": version, "buildid": build, "branch": value(text, "BetaKey") or "public",
            "jarSha256": hashlib.sha256(jar.read_bytes()).hexdigest(), "jarEntries": classes, "files": len(files)}, indent=2))
    if not classes or not files:
        sys.exit(f"Nothing found for the jar or the media: check the game layout ({partial.name} left for inspection).")
    with zipfile.ZipFile(partial) as check:
        if bad := check.testzip():
            sys.exit(f"Corrupted entry {bad} in {partial}")
    partial.rename(target)
    print(f"Kept: {target.name} ({classes} jar entries, {len(files)} files, {target.stat().st_size / 1e6:.0f} MB)")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--list", action="store_true")
    if parser.parse_args().list:
        print("\n".join(sorted(f.name for f in STORE.glob("*.zip"))) or "No builds kept.")
    else:
        backup(find_manifest())
