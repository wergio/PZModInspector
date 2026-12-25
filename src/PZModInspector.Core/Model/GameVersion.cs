using System.Globalization;
using System.Text.RegularExpressions;

namespace PZModInspector.Core.Model;

/// <summary>
/// Game version as Project Zomboid reads it (zombie.core.GameVersion, build 42.23): "major.minor", an optional ".patch"
/// and an optional suffix. Comparisons use major, minor and patch but not the suffix, exactly like the game.
/// </summary>
public readonly partial record struct GameVersion(int Major, int Minor, int Patch, string Suffix) : IComparable<GameVersion>
{
    /// <summary>The highest minor and patch; as the patch of a versionMax it means "any patch of that minor".</summary>
    public const int MaxPart = 999;

    /// <summary>ChooseGameInfo.minRequiredVersion: version folders below this are never picked.</summary>
    public static readonly GameVersion MinRequired = new(42, 0, 0, "");

    public int ToInt() => Major * 1_000_000 + Minor * 1000 + Patch;

    /// <summary>
    /// The lowest version folder a mod can use with this game: "major.0.0", never below <see cref="MinRequired"/>.
    /// Folders for earlier major versions are for an older game, like the mod.info in the root was for Build 41.
    /// </summary>
    public GameVersion FirstUsableFolder => Major > MinRequired.Major ? new GameVersion(Major, 0, 0, "") : MinRequired;

    public int CompareTo(GameVersion other) => ToInt().CompareTo(other.ToInt());

    public static bool operator <(GameVersion a, GameVersion b) => a.ToInt() < b.ToInt();
    public static bool operator >(GameVersion a, GameVersion b) => a.ToInt() > b.ToInt();
    public static bool operator <=(GameVersion a, GameVersion b) => a.ToInt() <= b.ToInt();
    public static bool operator >=(GameVersion a, GameVersion b) => a.ToInt() >= b.ToInt();

    /// <summary>
    /// Same rules as GameVersion.parse: the whole string must match "digits.digits[.digits][suffix]", with minor and patch
    /// up to 999. <paramref name="defaultPatch"/> is the patch when the text has none.
    /// </summary>
    public static bool TryParse(string? text, out GameVersion version, int defaultPatch = 0)
    {
        version = default;
        if (text is null)
            return false;
        var match = VersionPattern().Match(text);
        if (!match.Success)
            return false;
        var minor = TryParseInt(match.Groups[2].Value);
        var patch = match.Groups[3].Success ? TryParseInt(match.Groups[3].Value) : defaultPatch;
        if (minor > MaxPart || patch > MaxPart)
            return false;
        version = new GameVersion(TryParseInt(match.Groups[1].Value), minor, patch, match.Groups[4].Value);
        return true;
    }

    public static GameVersion Parse(string text) =>
        TryParse(text, out var v) ? v : throw new FormatException($"invalid game version \"{text}\"");

    /// <summary>
    /// ZomboidFileSystem.getGameVersionIntFromName, comparable with <see cref="ToInt"/>: "42" -> 42000000,
    /// "42.13" -> 42013000, "42.13.1" -> 42013000 (the patch of a folder does not count), anything that is not a number
    /// (e.g. "common") -> 0.
    /// </summary>
    public static int FolderNameToInt(string? name)
    {
        if (name is null)
            return 0;
        var parts = JavaSplit(name, '.');
        return parts.Count switch
        {
            0 => 0,
            1 => TryParseInt(parts[0]) * 1_000_000,
            _ => TryParseInt(parts[0]) * 1_000_000 + Math.Clamp(TryParseInt(parts[1]), 0, MaxPart) * 1000,
        };
    }

    /// <summary>Like the game ("42.23.0"), but "42.21" instead of "42.21.999" for a versionMax written without patch.</summary>
    public override string ToString() => Patch == MaxPart ? $"{Major}.{Minor}{Suffix}" : $"{Major}.{Minor}.{Patch}{Suffix}";

    /// <summary>PZMath.tryParseInt: Integer.parseInt or the default (0) on failure.</summary>
    internal static int TryParseInt(string s) =>
        int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>Java String.split semantics for a single-char separator: trailing empty strings are dropped.</summary>
    internal static List<string> JavaSplit(string s, char separator)
    {
        var parts = s.Split(separator).ToList();
        while (parts.Count > 0 && parts[^1].Length == 0)
            parts.RemoveAt(parts.Count - 1);
        if (parts.Count == 0 && s.Length == 0)
            parts.Add("");
        return parts;
    }

    [GeneratedRegex(@"^([0-9]+)\.([0-9]+)(?:\.([0-9]+))?([A-Za-z_+-][A-Za-z0-9_+.-]*)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
}
