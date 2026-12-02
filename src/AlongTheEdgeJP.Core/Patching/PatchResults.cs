namespace AlongTheEdgeJP.Core.Patching;

public enum PatchStatus
{
    /// <summary>The game is in its original state (fonts identical to ours may be there; they are not in the way).</summary>
    NotApplied,

    /// <summary>
    /// Japanese is installed and up to date, or it was installed by a newer version of this tool
    /// (<see cref="PatchInspection.InstalledByNewerVersion"/>; this tool then does not offer to reapply).
    /// </summary>
    Applied,

    /// <summary>Japanese is installed, but the game was updated or this tool has a newer translation.</summary>
    UpdateAvailable,

    /// <summary>
    /// Japanese was installed, but something is wrong: added files are missing, changed or unreadable, a font its config.json
    /// names is missing (recorded or not), or the apply was interrupted (<see cref="PatchInspection.Manifest"/> is set:
    /// repair or restore), or the manifest is missing or broken
    /// while files of this tool remain (<see cref="PatchInspection.Manifest"/> is null and
    /// <see cref="PatchInspection.Leftovers"/> lists what <see cref="Patcher.Restore"/> removes). With neither a manifest nor
    /// leftovers, the state could not be read (see the details) and only a re-check helps.
    /// </summary>
    Damaged,

    /// <summary>
    /// Files that this tool did not create are in the way (<see cref="PatchInspection.ForeignFiles"/>: in the ja-JP folder,
    /// or fonts named like ours), the game has another Japanese locale (<see cref="PatchInspection.OtherJapaneseLocales"/>),
    /// or a newer version of this tool wrote the manifest in a format this version does not know
    /// (<see cref="PatchInspection.InstalledByNewerVersion"/>). The tool will not touch anything.
    /// Or another Japanese replaced files this tool had added to the ja-JP folder (<see cref="PatchInspection.ReplacedFiles"/>,
    /// with the manifest set): the tool never removes or replaces them, and <see cref="Patcher.Restore"/> removes only the
    /// record and the rest of this tool's files that nothing uses.
    /// </summary>
    Conflict,
}

public sealed record PatchInspection(
    PatchStatus Status,
    PatchManifest? Manifest,
    IReadOnlyList<string> Details,
    bool GameUpdated,
    bool NewerTranslation)
{
    /// <summary>
    /// Files that this tool left although there is no usable manifest (it is missing or broken), relative to the game folder.
    /// Every one was verified as this tool's: config.json and fonts identical to ours, localizable.strings with our generated
    /// header, our temporary files and the manifest file itself. <see cref="Patcher.Restore"/> removes exactly these (checked
    /// again when it runs). Only set when the status is <see cref="PatchStatus.Damaged"/> and the manifest is null.
    /// </summary>
    public IReadOnlyList<string> Leftovers { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Files and folders in the ja-JP folder, and fonts named like ours, that this tool did not create or cannot verify as
    /// its own (relative to the game folder). The tool never touches them; the user has to move or delete them. Never
    /// another locale (see <see cref="OtherJapaneseLocales"/>). Only set when the status is <see cref="PatchStatus.Conflict"/>.
    /// </summary>
    public IReadOnlyList<string> ForeignFiles { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Other locale folders whose config.json is Japanese (relative to the game folder), in any state. One may be the
    /// game's official Japanese: it is never to be removed on this tool's advice. Without our installation, it makes the
    /// status <see cref="PatchStatus.Conflict"/> (this tool does not add a second Japanese), and Reapply refuses while one exists.
    /// </summary>
    public IReadOnlyList<string> OtherJapaneseLocales { get; init; } = Array.Empty<string>();

    /// <summary>True when the installed patch is from a newer version of this tool than the running one.</summary>
    public bool InstalledByNewerVersion { get; init; }

    /// <summary>
    /// Files this tool added to the ja-JP folder that were replaced since by files that are not this tool's (as recorded,
    /// relative to the game folder): a localizable.strings without this tool's generated header, and a config.json that
    /// changed together with such a localizable.strings or while the folder has a *.strings file this tool did not record
    /// (another Japanese's text under another name). E.g. a game update installed the official Japanese in the same
    /// folder, or another Japanese translation was copied over this one.
    /// The status is then <see cref="PatchStatus.Conflict"/> with <see cref="Manifest"/> set: <see cref="Patcher.Reapply"/>
    /// refuses, and <see cref="Patcher.Restore"/> never removes these files (<see cref="RestoreResult.KeptLocaleFiles"/>).
    /// When config.json is one of them, the language the game lists is that other Japanese's: Restore leaves every file of
    /// the folder and removes only the record and this tool's unchanged fonts that no locale uses (the ja-JP config.json
    /// counts). Otherwise this tool's config.json is removed with the rest of this tool's files. An edit that keeps the
    /// generated header, or a config.json that changed alone (whatever fonts it names, e.g. the user chose another font),
    /// is the user's edit instead (status <see cref="PatchStatus.Damaged"/>, as for any changed file).
    /// </summary>
    public IReadOnlyList<string> ReplacedFiles { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Why <see cref="Patcher.Restore"/> would refuse now and change nothing: found by the checks it makes before changing
    /// anything, run without changing anything. Empty when it may run (it can still fail, e.g. on a file in use). Set when
    /// <see cref="Manifest"/> is set or there are <see cref="Leftovers"/>. Each one blocks <see cref="Patcher.Reapply"/> too.
    /// </summary>
    public IReadOnlyList<Blocker> RestoreBlockers { get; init; } = Array.Empty<Blocker>();

    /// <summary>
    /// Why <see cref="Patcher.Reapply"/> (to update or to repair) would refuse now and change nothing, found the same way;
    /// empty when it may run. Includes <see cref="RestoreBlockers"/>. Only meaningful when <see cref="Manifest"/> is set:
    /// without a manifest, Reapply always refuses.
    /// </summary>
    public IReadOnlyList<Blocker> ReapplyBlockers { get; init; } = Array.Empty<Blocker>();

    /// <summary>
    /// Why <see cref="Patcher.Apply"/> would refuse now and change nothing: found by the checks it makes before writing
    /// anything (a junction or symbolic link where it writes, the game's English text it makes the Japanese text from),
    /// run without changing anything. Empty when it may run (it can still fail, e.g. on a file in use). Only set when the
    /// status is <see cref="PatchStatus.NotApplied"/> (in any other state, Apply refuses anyway).
    /// </summary>
    public IReadOnlyList<Blocker> ApplyBlockers { get; init; } = Array.Empty<Blocker>();
}

/// <summary>What kind of reason keeps an operation from running (what the user can do about it).</summary>
public enum BlockerKind
{
    /// <summary>A file cannot be read now (e.g. another program holds it, or the permissions): possible again once it can.</summary>
    Unreadable,

    /// <summary>A junction or symbolic link where this tool changes files: this tool never writes or deletes through one.</summary>
    Link,

    /// <summary>
    /// Another Japanese is in the game (maybe the official one), in another locale folder or in place of files this tool
    /// added: this tool never removes or replaces it.
    /// </summary>
    OtherJapanese,

    /// <summary>
    /// A file in the way of a new installation, which the user may move or delete (<see cref="Blocker.File"/>): a file in
    /// the ja-JP folder that this tool did not record, a font named like ours that is not ours, or a recorded font that
    /// changed (it may be the game's or a mod's now).
    /// </summary>
    InTheWay,

    /// <summary>
    /// The game's English text is missing, or no entry can be read from it (a new installation is made from it): verifying
    /// the game files in Steam puts it back. <see cref="Blocker.Detail"/> says which, and that.
    /// </summary>
    MissingEnglish,
}

/// <summary>One reason why an operation would refuse and change nothing.</summary>
/// <param name="Kind">The kind of reason.</param>
/// <param name="Detail">A line for the details, in the form of the other details (paths relative to the game folder).</param>
/// <param name="File">
/// The file the reason is about, relative to the game folder, when there is one: for <see cref="BlockerKind.InTheWay"/>, the
/// file to move or delete; for <see cref="BlockerKind.Unreadable"/>, the file (or folder) that could not be read.
/// </param>
public sealed record Blocker(BlockerKind Kind, string Detail, string? File = null);

public sealed record ApplyResult(int Translated, int FilledFromSource, IReadOnlyList<string> Files);

/// <summary>What a restore removed and what it left in place, by reason (paths relative to the game folder).</summary>
public sealed record RestoreResult(
    IReadOnlyList<string> Removed,
    IReadOnlyList<string> KeptModified,
    IReadOnlyList<string> AlreadyMissing)
{
    /// <summary>Recorded fonts that were changed since they were added (they may be someone else's now): left in place.</summary>
    public IReadOnlyList<string> ChangedFonts { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Fonts of this tool that another locale's config.json uses (the game's or a mod's), or the config.json of the other
    /// Japanese left in the ja-JP folder (<see cref="KeptLocaleFonts"/>): left in place.
    /// </summary>
    public IReadOnlyList<string> SharedFonts { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The fonts of <see cref="SharedFonts"/> that only the other Japanese left in the ja-JP folder uses: its config.json
    /// (see <see cref="KeptLocaleFiles"/>) names them, and no other locale does.
    /// </summary>
    public IReadOnlyList<string> KeptLocaleFonts { get; init; } = Array.Empty<string>();

    /// <summary>Recorded fonts that this tool has never shipped (a tampered record, or a newer version's font): left in place.</summary>
    public IReadOnlyList<string> UnknownFonts { get; init; } = Array.Empty<string>();

    /// <summary>Every font left in place (changed, shared and unknown).</summary>
    public IReadOnlyList<string> KeptFonts => [.. ChangedFonts, .. SharedFonts, .. UnknownFonts];

    /// <summary>Folders this tool created that could not be removed although nothing of ours is left in them.</summary>
    public IReadOnlyList<string> FoldersLeft { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Recorded files of the ja-JP folder left in place because they are not this tool's any more
    /// (<see cref="PatchInspection.ReplacedFiles"/>), and, when config.json is one of them, every other recorded file of the
    /// folder too (the language the game lists is that other Japanese's; only the record and this tool's fonts that no
    /// locale uses were removed then).
    /// </summary>
    public IReadOnlyList<string> KeptLocaleFiles { get; init; } = Array.Empty<string>();
}
