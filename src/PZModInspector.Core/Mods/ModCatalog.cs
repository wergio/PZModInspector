using PZModInspector.Core.Model;

namespace PZModInspector.Core.Mods;

/// <summary>Every mod folder found on disk, indexed the way the game resolves mod ids.</summary>
public sealed class ModCatalog
{
    private readonly Dictionary<string, List<InstalledMod>> _byId;
    private readonly Dictionary<string, List<InstalledMod>> _invalidById;
    private readonly Dictionary<string, string> _renamedIds = new(StringComparer.Ordinal);

    public ModCatalog(
        IReadOnlyList<InstalledMod> mods,
        IReadOnlyList<InstalledMod> invalidMods,
        IReadOnlyList<IgnoredModFolder> ignoredFolders,
        IReadOnlySet<ulong> workshopItemFolders)
    {
        Mods = mods;
        InvalidMods = invalidMods;
        IgnoredFolders = ignoredFolders;
        WorkshopItemFolders = workshopItemFolders;
        _byId = Group(mods);
        _invalidById = Group(invalidMods);
        ByWorkshopItem = mods.Concat(invalidMods)
            .Where(m => m.WorkshopId is not null)
            .GroupBy(m => m.WorkshopId!.Value)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<InstalledMod>)g.OrderBy(m => m.ScanOrder).ToList());

        // Only the folder the game uses for an id declares its old ids; the first mod in scan order wins.
        foreach (var mod in _byId.Values.Select(list => list[0]).OrderBy(m => m.ScanOrder))
        foreach (var oldId in mod.Info.RenamedFromIds)
            _renamedIds.TryAdd(oldId, mod.Id);
        foreach (var info in mods.Select(m => m.Info))
        {
            info.Require = WithCurrentIds(info.Require);
            info.Incompatible = WithCurrentIds(info.Incompatible);
            info.LoadAfter = WithCurrentIds(info.LoadAfter);
            info.LoadBefore = WithCurrentIds(info.LoadBefore);
        }
    }

    /// <summary>Folders with a valid mod.info, in the game's scan order.</summary>
    public IReadOnlyList<InstalledMod> Mods { get; }

    /// <summary>Folders whose mod.info the game rejects (bad versionMin, pack, tiledef...): their id is unknown to the game.</summary>
    public IReadOnlyList<InstalledMod> InvalidMods { get; }

    public IReadOnlyList<IgnoredModFolder> IgnoredFolders { get; }

    /// <summary>Workshop item ids that have a folder in steamapps\workshop\content\108600.</summary>
    public IReadOnlySet<ulong> WorkshopItemFolders { get; }

    public IReadOnlyDictionary<ulong, IReadOnlyList<InstalledMod>> ByWorkshopItem { get; }

    /// <summary>
    /// ChooseGameInfo.resolveModId: the id a renamed mod has now, for an id no installed mod has but one declares in
    /// renamedFromId=; any other id is returned as it is.
    /// </summary>
    public string CurrentId(string id) => !_byId.ContainsKey(id) && _renamedIds.TryGetValue(id, out var current) ? current : id;

    /// <summary>
    /// The folder the game uses for this id, also an old one: the first valid one in scan order (ChooseGameInfo.getModDetails).
    /// </summary>
    public InstalledMod? Find(string id) => _byId.TryGetValue(CurrentId(id), out var list) ? list[0] : null;

    /// <summary>All valid folders declaring this id; more than one means a duplicate.</summary>
    public IReadOnlyList<InstalledMod> FindAll(string id) => _byId.TryGetValue(id, out var list) ? list : [];

    public IReadOnlyList<InstalledMod> FindInvalid(string id) => _invalidById.TryGetValue(id, out var list) ? list : [];

    public IgnoredModFolder? FindLegacy(string id) =>
        IgnoredFolders.FirstOrDefault(f => string.Equals(f.LegacyId, id, StringComparison.Ordinal));

    /// <summary>
    /// ChooseGameInfo.Mod.withCurrentIds: the lists of mod.info are read with the renamed mods under their new id. An id with
    /// spaces around it is not found, like in the game.
    /// </summary>
    private IReadOnlyList<string>? WithCurrentIds(IReadOnlyList<string>? ids) => ids?.Select(CurrentId).ToList();

    private static Dictionary<string, List<InstalledMod>> Group(IEnumerable<InstalledMod> mods) =>
        mods.GroupBy(m => m.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(m => m.ScanOrder).ToList(), StringComparer.Ordinal);
}
