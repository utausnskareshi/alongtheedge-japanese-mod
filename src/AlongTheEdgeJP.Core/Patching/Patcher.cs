using AlongTheEdgeJP.Core.Strings;

namespace AlongTheEdgeJP.Core.Patching;

/// <summary>
/// Adds the Japanese locale to the game and removes it again.
/// The patch only ever ADDS files (a new locale folder and font files); no original game file is
/// modified, so restoring means deleting exactly the files this tool added.
/// <list type="bullet">
/// <item>Apply records the files it is about to add in the manifest first (marked in progress), then writes the fonts,
/// localizable.strings and config.json last, so an interruption at any point can be cleaned up.</item>
/// <item>Restore and Reapply are all-or-nothing: the installed files are first moved aside (renamed), and deleted only once
/// all of them could be moved; otherwise everything is put back.</item>
/// <item>The fonts folder belongs to the game: only fonts this tool has shipped are ever removed, and never one that
/// changed or that another locale uses.</item>
/// </list>
/// </summary>
public sealed partial class Patcher
{
    internal const string HeaderTitle = "Along the Edge 日本語化パッチ（非公式・有志翻訳）";
    internal const string HeaderNotice = "このファイルは日本語化パッチツールが生成しました。手で編集しないでください。";

    /// <summary>
    /// Fonts that this tool has shipped in any version (add the fonts of every release here, also when a later version
    /// stops shipping one). Only these and the payload's fonts may ever be removed from the game's fonts folder: a record
    /// alone never makes another font removable (it may have been tampered with, or written by a newer version).
    /// </summary>
    internal static readonly IReadOnlyList<string> ShippedFonts = ["MPLUSRounded1c-Regular.ttf", "MPLUSRounded1c-Bold.ttf"];

    private const string MissingEnglish = "ゲームの英語テキストが見つかりません。Steam で「ゲームファイルの整合性を確認」を実行してください。";
    private const string EmptyEnglish = "ゲームの英語テキストを読み込めませんでした。Steam で「ゲームファイルの整合性を確認」を実行してください。";
    private const string NewerFormatRefusal = "より新しいバージョンのツールで日本語化されているため、このツールでは変更できません。新しいバージョンのツールを使ってください。";
    private const string ApplyNothingChanged = "日本語化できませんでした（何も変更していません）。";
    private const string RestoreNothingChanged = "元に戻せませんでした（何も変更していません）。";
    private const string ReapplyNothingChanged = "再適用できませんでした（何も変更していません）。";

    private const string ReplacedNote =
        $"日本語化の後に、locales/{GameConstants.TargetLocale} のファイルが、このツールのものではないものに置き換えられています（公式の日本語、または別の日本語化の可能性があります）。";

    private readonly GameLocation game;
    private readonly PatchPayload payload;
    private readonly IGameProcessDetector processes;
    private readonly Action<string> log;
    private readonly GameFiles files;
    private Dictionary<string, string>? payloadFontHashes;

    public Patcher(GameLocation game, PatchPayload payload, IGameProcessDetector? processes = null, Action<string>? log = null)
    {
        payload.Validate();
        this.game = game;
        this.payload = payload;
        this.processes = processes ?? new GameProcessDetector();
        this.log = log ?? (_ => { });
        files = new GameFiles(game, this.log);
    }

    /// <summary>True while the game is running (Apply, Restore and Reapply then refuse to change anything).</summary>
    public bool IsGameRunning()
    {
        try
        {
            return processes.IsGameRunning(game);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            log($"Could not check whether the game is running: {Describe(ex)}");
            return false;
        }
    }

    /// <summary>Installs the Japanese locale. Everything written is rolled back if any step fails.</summary>
    public ApplyResult Apply()
    {
        EnsureGameNotRunning();
        var inspection = Inspect();
        if (inspection.Status != PatchStatus.NotApplied)
        {
            throw new PatchException(ApplyRefusal(inspection));
        }

        InstallPlan plan;
        try
        {
            EnsureNoLinks();
            plan = BuildPlan(replaced: null);
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            throw Fail(ApplyNothingChanged, ex);
        }

        try
        {
            return Install(plan, Array.Empty<string>());
        }
        catch (InstallFailedException failure)
        {
            var context = failure.NotRemoved.Count > 0
                ? (failure.ConfigStays
                      ? "日本語化に失敗しました。変更を取り消そうとしましたが、config.json を削除できなかったため、" +
                        "ゲームが文章やフォントのない日本語を表示しないよう、ほかの追加したファイルも残しました。残っているファイル:\n"
                      : "日本語化に失敗しました。変更を取り消しましたが、次のファイルを削除できませんでした:\n") +
                  string.Join("\n", failure.NotRemoved) +
                  "\nゲームや他のアプリを閉じてから、「元に戻す」で削除してください。"
                : failure.FoldersLeft.Count > 0
                    ? "日本語化に失敗したため、変更を取り消しました。"
                    : "日本語化に失敗したため、変更をすべて取り消しました。";
            throw Fail(context + FoldersLeftNote(failure.FoldersLeft), failure.Cause);
        }
    }

    /// <summary>
    /// Removes the files this tool added, all or nothing.
    /// When files in the ja-JP folder were changed since they were added (they may hold the user's edits), nothing is removed
    /// unless <paramref name="removeModifiedFiles"/> is true; the result lists them in <see cref="RestoreResult.KeptModified"/>.
    /// Fonts that changed, that another locale uses or that this tool never shipped are never removed (listed by reason in
    /// the result). Files of the ja-JP folder that another Japanese replaced (<see cref="PatchInspection.ReplacedFiles"/>)
    /// are never removed, whatever <paramref name="removeModifiedFiles"/> says, and nothing else of the folder either when
    /// config.json is one of them; fonts that a config.json left in place names stay (<see cref="RestoreResult.KeptLocaleFiles"/>).
    /// Without a usable manifest, the leftovers verified as this tool's are removed
    /// (<see cref="PatchInspection.Leftovers"/>), and nothing at all when anything else is in the way. Folders this tool
    /// created are removed once empty; the result lists those that could not be (<see cref="RestoreResult.FoldersLeft"/>).
    /// </summary>
    public RestoreResult Restore(bool removeModifiedFiles = false)
    {
        EnsureGameNotRunning();
        var read = ManifestReader.Read(game);
        return read.State switch
        {
            ManifestState.Valid => RestoreInstalled(read.Manifest!, removeModifiedFiles),
            ManifestState.NewerFormat => throw new PatchException(NewerFormatRefusal),
            ManifestState.Unreadable => throw Fail(RestoreNothingChanged, files.Fail(read.Error!, game.ManifestPath)),
            _ => RestoreLeftovers(read),
        };
    }

    /// <summary>
    /// Installs this tool's translation again over the current installation (after a game update, for a newer translation,
    /// or to repair it). Everything is checked before anything changes; if the new installation fails, the previous one is
    /// put back. <paramref name="removeModifiedFiles"/> allows replacing files in the ja-JP folder that were changed, but
    /// never files that another Japanese replaced (<see cref="PatchInspection.ReplacedFiles"/>): then nothing is changed.
    /// A recorded font that another locale uses is left in place and stays recorded; a recorded font this tool never
    /// shipped is left in place and is no longer recorded.
    /// </summary>
    public ApplyResult Reapply(bool removeModifiedFiles = false)
    {
        EnsureGameNotRunning();
        var read = ManifestReader.Read(game);
        switch (read.State)
        {
            case ManifestState.NewerFormat:
                throw new PatchException(NewerFormatRefusal);
            case ManifestState.Unreadable:
                throw Fail(ReapplyNothingChanged, files.Fail(read.Error!, game.ManifestPath));
            case ManifestState.Missing or ManifestState.Invalid:
                throw new PatchException(
                    "日本語化の記録ファイルがない、または読み込めないため、再適用できません（何も変更していません）。\n" +
                    "「元に戻す」で取り除いてから、日本語化し直してください。");
        }

        var manifest = read.Manifest!;
        RemovalPlan removal;
        InstallPlan plan;
        try
        {
            EnsureNoLinks();
            var others = ReadOtherLocales();
            removal = PlanRemoval(manifest, removeModifiedFiles, others);
            if (removal.Replaced.Count > 0)
            {
                throw new PatchException(ReplacedNote + "このツールでは置き換えません:\n" + string.Join("\n", removal.Replaced));
            }

            if (removal.Modified.Count > 0)
            {
                throw new PatchException("日本語化の後に変更されたファイルがあります:\n" + string.Join("\n", removal.Modified));
            }

            if (removal.ChangedFonts.Count > 0)
            {
                throw new PatchException(
                    "日本語化の後に変更されたフォントがあります（ゲームや他の MOD のものの可能性があるため、このツールでは置き換えません）:\n" +
                    string.Join("\n", removal.ChangedFonts));
            }

            var replaced = new HashSet<string>(removal.Remove, StringComparer.OrdinalIgnoreCase) { game.ManifestPath };
            var conflicts = ConflictMessages(FindInstallConflicts(replaced, others));
            if (conflicts.Count > 0)
            {
                throw new PatchException(string.Join("\n", conflicts));
            }

            foreach (var font in removal.UnknownFonts)
            {
                log($"Not recorded again: {font} (not a font this tool ships; it is left as it is)");
            }

            // Fonts that another locale uses stay in place and stay recorded, so that a later restore removes them once
            // nothing uses them any more.
            plan = BuildPlan(replaced, removal.SharedFonts);
        }
        catch (Exception ex) when (ex is PatchException || GameFiles.IsFileError(ex))
        {
            throw Fail(ReapplyNothingChanged, ex);
        }

        var aside = MoveAside(
            removal.Remove.Append(game.ManifestPath),
            new List<string>(),
            ReapplyNothingChanged,
            "再適用できませんでした。途中でエラーが発生し、次のファイルは名前を変えたまま残っています（「元に戻す」で削除できます）:");

        ApplyResult result;
        try
        {
            result = Install(plan, manifest.CreatedDirectories);
        }
        catch (InstallFailedException failure)
        {
            // Files that could not be put back still have their temporary name (<name>.old.atejp-tmp): the message lists that name.
            var notPutBack = aside.PutBack();
            if (failure.NotRemoved.Count == 0 && notPutBack.Count == 0)
            {
                log("Reapply failed; the previous installation was put back");
                throw Fail("再適用に失敗したため、元の状態に戻しました。" + FoldersLeftNote(failure.FoldersLeft), failure.Cause);
            }

            throw Fail(
                "再適用に失敗し、元の状態にも戻せませんでした。次のファイルを確認してください:\n" +
                string.Join("\n", failure.NotRemoved.Concat(notPutBack.Select(game.ToRelative))) +
                "\n「元に戻す」で日本語化を取り除いてから、日本語化し直してください。" +
                FoldersLeftNote(failure.FoldersLeft),
                failure.Cause);
        }

        foreach (var left in aside.Delete("Removed the previous"))
        {
            log($"Could not delete {left}; the next restore removes it");
        }

        return result;
    }

    /// <summary>True when localizable.strings starts with the header this tool writes.</summary>
    internal static bool IsGeneratedStrings(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var buffer = new byte[1024];
        var count = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);

        // Saved again by an editor, the file may have a byte order mark or CRLF line ends (the game reads it all the same).
        var text = StringsFile.Encoding.GetString(buffer, 0, count).TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal);
        var prefix = $"/*\n * {HeaderTitle} v";
        if (!text.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var lineEnd = text.IndexOf('\n', prefix.Length);
        return lineEnd >= 0 && text.AsSpan(lineEnd).StartsWith($"\n * {HeaderNotice}\n", StringComparison.Ordinal);
    }

    private static string DecodeText(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), StringsFile.Encoding, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static bool SameHash(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string Describe(Exception ex) =>
        $"{ex.GetType().Name}: {ex.Message}" + (ex.InnerException is { } inner ? $" <- {inner.GetType().Name}: {inner.Message}" : string.Empty);

    /// <summary>The folders this tool created that could not be removed although nothing of ours is left in them.</summary>
    private static string FoldersLeftNote(IReadOnlyList<string> folders) =>
        folders.Count == 0
            ? string.Empty
            : "\n作成した次のフォルダを削除できませんでした。必要なければ、手で削除してください:\n" + string.Join("\n", folders);

    private static string ApplyRefusal(PatchInspection inspection) => inspection switch
    {
        { Status: PatchStatus.Conflict, ReplacedFiles.Count: > 0 } => "ゲームに別の日本語があるため、中止しました。\n" + string.Join("\n", inspection.Details),
        { Status: PatchStatus.Conflict, InstalledByNewerVersion: true } => NewerFormatRefusal,
        { Status: PatchStatus.Conflict, ForeignFiles.Count: 0, OtherJapaneseLocales.Count: > 0 } =>
            "ゲームに別の日本語があるため、中止しました。\n" + string.Join("\n", inspection.Details),
        { Status: PatchStatus.Conflict } =>
            "このツール以外で追加された日本語ファイルがあるため、中止しました。\n" + string.Join("\n", inspection.Details),
        { Manifest: null, Leftovers.Count: > 0 } =>
            "前回の日本語化のファイルが残っているため、中止しました。「元に戻す」で取り除いてから、もう一度お試しください。\n" +
            string.Join("\n", inspection.Details),
        { Manifest: null } => "状態を確認できないため、中止しました。\n" + string.Join("\n", inspection.Details),
        { Manifest.InProgress: true } =>
            "前回の日本語化が途中で中断されているため、中止しました。「修復する」で日本語化し直すか、「元に戻す」で取り除いてください。",
        { Status: PatchStatus.Damaged } =>
            "既に日本語化されています（一部のファイルに問題があります）。「修復する」で日本語化し直すか、「元に戻す」で取り除いてください。",
        _ => "既に日本語化されています。",
    };

    private void EnsureGameNotRunning()
    {
        if (IsGameRunning())
        {
            throw new PatchException("Along the Edge が起動中です。ゲームを終了してから、もう一度お試しください。");
        }
    }

    /// <summary>Refuses to write or delete through a junction or symbolic link below the game folder.</summary>
    private void EnsureNoLinks()
    {
        foreach (var path in game.ManagedFolders.Append(game.ManifestPath))
        {
            if (files.IsLink(path))
            {
                throw new PatchException(LinkRefusal(path));
            }
        }
    }

    private string LinkRefusal(string path) =>
        $"ゲームのフォルダの中にジャンクションまたはシンボリックリンク（{game.ToRelative(path)}）があるため、安全のため中止しました。";

    /// <summary>Error for the user: what happened (<paramref name="context"/>, including the resulting state) and why.</summary>
    private PatchException Fail(string context, Exception ex)
    {
        string reason;
        bool accessDenied;
        Exception? inner;
        if (ex is PatchException patch)
        {
            (reason, accessDenied, inner) = (patch.Message, patch.AccessDenied, patch.InnerException);
        }
        else if (GameFiles.IsFileError(ex))
        {
            var failure = files.Fail(ex, null);
            (reason, accessDenied, inner) = (failure.Message, failure.AccessDenied, failure.InnerException ?? ex);
        }
        else
        {
            (reason, accessDenied, inner) = (ex.Message, false, ex);
        }

        var message = context + "\n\n" + reason;
        return inner is null
            ? new PatchException(message) { AccessDenied = accessDenied }
            : new PatchException(message, inner) { AccessDenied = accessDenied };
    }

    private string PayloadFontHash(string name)
    {
        payloadFontHashes ??= payload.Fonts.ToDictionary(f => f.Key, f => FileHash.Sha256(f.Value), StringComparer.Ordinal);
        return payloadFontHashes[name];
    }

    /// <summary>True for a font this tool ships now (<see cref="PatchPayload.Fonts"/>) or shipped before (<see cref="ShippedFonts"/>).</summary>
    private bool IsShippedFont(string name) =>
        payload.Fonts.Keys.Contains(name, StringComparer.OrdinalIgnoreCase) || ShippedFonts.Contains(name, StringComparer.OrdinalIgnoreCase);

    // ---- Apply ----

    /// <summary>Everything needed to install, computed before anything is written.</summary>
    /// <param name="replaced">Files that will be moved aside first.</param>
    /// <param name="kept">Records of fonts that stay in place (another locale uses them): recorded again as they are, not written.</param>
    private InstallPlan BuildPlan(IReadOnlySet<string>? replaced, IReadOnlyList<ManifestFile>? kept = null)
    {
        kept ??= Array.Empty<ManifestFile>();
        var keptPaths = kept.Select(f => game.ResolveManagedPath(f.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(game.SourceStringsPath))
        {
            throw new PatchException(MissingEnglish);
        }

        var sourceBytes = files.ReadAllBytes(game.SourceStringsPath);
        var source = StringsFile.Parse(DecodeText(sourceBytes));
        if (source.Count == 0)
        {
            throw new PatchException(EmptyEnglish);
        }

        var translation = StringsFile.Parse(payload.TranslationText);
        if (translation.Count == 0)
        {
            throw new PatchException("翻訳データが空です。");
        }

        var merged = TranslationMerger.Merge(source, translation);
        log($"Merged: translated={merged.Translated}, filled from en-US={merged.FilledFromSource.Count}, translation-only={merged.TranslationOnly}");
        var stringsData = StringsFile.Encoding.GetBytes(StringsFile.Write(merged.Entries, BuildHeader(merged)));

        // Fonts first and config.json (which makes the game list the language) last.
        var planned = new List<PlannedFile>();
        foreach (var name in payload.Fonts.Keys.Order(StringComparer.Ordinal))
        {
            var path = Path.Combine(game.FontsDirectory, name);
            if (File.Exists(path) && replaced?.Contains(path) != true)
            {
                if (!SameHash(files.Hash(path), PayloadFontHash(name)))
                {
                    throw new PatchException($"フォント {name} が既にあるため、中止しました。");
                }

                log(keptPaths.Contains(path)
                    ? $"Kept {path}: another locale uses it (it stays recorded)"
                    : $"Kept {path}: the same font is already there (not recorded, so it stays after restoring)");
                continue;
            }

            planned.Add(new PlannedFile(path, payload.Fonts[name]));
        }

        planned.Add(new PlannedFile(game.TargetStringsPath, stringsData));
        planned.Add(new PlannedFile(game.TargetConfigPath, StringsFile.Encoding.GetBytes(payload.LocaleConfigText)));

        var manifest = new PatchManifest
        {
            Version = payload.Version,
            PayloadHash = payload.ContentHash,
            InstalledAt = DateTimeOffset.Now,
            GameBuildId = game.BuildId,
            SourceStringsSha256 = FileHash.Sha256(sourceBytes),
            TranslatedEntries = merged.Translated,
            FilledFromSourceEntries = merged.FilledFromSource.Count,
            Files = kept
                .Select(f => new ManifestFile { Path = f.Path, Sha256 = f.Sha256, Size = f.Size })
                .Concat(planned.Select(f => new ManifestFile { Path = game.ToRelative(f.Path), Sha256 = FileHash.Sha256(f.Data), Size = f.Data.LongLength }))
                .ToList(),
        };
        return new InstallPlan(planned, manifest, merged);
    }

    /// <summary>Writes the planned files; on failure, deletes what it wrote and throws <see cref="InstallFailedException"/>.</summary>
    private ApplyResult Install(InstallPlan plan, IEnumerable<string> previousDirectories)
    {
        var manifest = plan.Manifest;
        var created = new List<string>();
        var recordedAsCreated = new List<string>();
        var attempted = new List<string>();
        var written = new List<string>();
        try
        {
            foreach (var dir in new[] { game.TargetLocaleDirectory, game.FontsDirectory })
            {
                if (!Directory.Exists(dir))
                {
                    files.CreateDirectory(dir);
                    created.Add(dir);
                    recordedAsCreated.Add(dir);
                    log($"Created folder {dir}");
                }
                else if (GameLocation.SamePath(dir, game.TargetLocaleDirectory) && !Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    // An empty ja-JP folder (e.g. left by an interrupted run) holds nothing of anyone's: it is recorded as
                    // created, so that a restore removes it again once empty (a failed apply leaves it as it was).
                    recordedAsCreated.Add(dir);
                    log($"Recorded the empty folder {dir} as created");
                }
            }

            // The record comes first: whatever happens later, every file that may exist is listed.
            manifest.CreatedDirectories = previousDirectories
                .Concat(recordedAsCreated.Select(game.ToRelative))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            manifest.InProgress = true;
            attempted.Add(game.ManifestPath);
            files.WriteNew(game.ManifestPath, StringsFile.Encoding.GetBytes(manifest.ToJson()));
            written.Add(game.ManifestPath);
            log($"Recorded the files to add in {game.ManifestPath}");

            foreach (var file in plan.Files)
            {
                attempted.Add(file.Path);
                files.WriteNew(file.Path, file.Data);
                written.Add(file.Path);
                log($"Added {file.Path}");
            }

            foreach (var file in manifest.Files)
            {
                if (!SameHash(files.Hash(game.ResolveManagedPath(file.Path)), file.Sha256))
                {
                    throw new PatchException($"書き込んだファイルの確認に失敗しました: {file.Path}");
                }
            }

            manifest.InProgress = false;
            files.Replace(game.ManifestPath, StringsFile.Encoding.GetBytes(manifest.ToJson()));
            log("Completed the record");
        }
        catch (Exception ex)
        {
            log($"Apply failed, rolling back: {Describe(ex)}");
            var notRemoved = RollBack(attempted, written, out var configStays);
            var foldersLeft = RemoveEmptyDirectories(created).Select(game.ToRelative).ToList();
            throw new InstallFailedException(ex, notRemoved, foldersLeft) { ConfigStays = configStays };
        }

        return new ApplyResult(plan.Merged.Translated, plan.Merged.FilledFromSource.Count, manifest.Files.Select(f => f.Path).ToList());
    }

    /// <summary>
    /// Deletes what <see cref="Install"/> wrote, newest first (config.json, written last, first), and the temporary files
    /// of every file it started to write. When config.json cannot be deleted, the text and fonts written before it stay
    /// too (<paramref name="configStays"/>), so that the game never lists the language without them.
    /// Returns what was not deleted; the manifest is then kept, so that those files stay recorded.
    /// </summary>
    private List<string> RollBack(List<string> attempted, List<string> written, out bool configStays)
    {
        var notRemoved = new List<string>();
        configStays = false;
        foreach (var path in written.Where(p => p != game.ManifestPath).Reverse())
        {
            if (configStays)
            {
                log($"Kept {path}: config.json could not be deleted, and the game lists the language while it is there");
                notRemoved.Add(game.ToRelative(path));
            }
            else if (files.TryDeleteFile(path))
            {
                log($"Rolled back {path}");
            }
            else
            {
                notRemoved.Add(game.ToRelative(path));
                configStays = GameLocation.SamePath(path, game.TargetConfigPath);
            }
        }

        foreach (var temp in attempted.Select(p => p + GameFiles.TempSuffix))
        {
            if (!files.TryDeleteFile(temp))
            {
                notRemoved.Add(game.ToRelative(temp));
            }
        }

        if (written.Contains(game.ManifestPath))
        {
            if (notRemoved.Count > 0)
            {
                log("Kept the record so that the files left behind stay listed");
            }
            else if (!files.TryDeleteFile(game.ManifestPath))
            {
                notRemoved.Add(game.ToRelative(game.ManifestPath));
            }
        }

        return notRemoved;
    }

    private IEnumerable<string> BuildHeader(MergeResult merged)
    {
        yield return $"{HeaderTitle} v{payload.Version}";
        yield return HeaderNotice;
        yield return "原作: Nova-box (All rights reserved) / 翻訳: 歌うＬＩＮＥ彼氏";
        yield return $"翻訳済み: {merged.Translated} 件 / お使いのゲームの英語テキストで補った項目: {merged.FilledFromSource.Count} 件";
    }

    // ---- Restore ----

    private RestoreResult RestoreInstalled(PatchManifest manifest, bool removeModifiedFiles)
    {
        RemovalPlan plan;
        try
        {
            EnsureNoLinks();
            plan = PlanRemoval(manifest, removeModifiedFiles, ReadOtherLocales());
        }
        catch (Exception ex) when (ex is PatchException || GameFiles.IsFileError(ex))
        {
            throw Fail(RestoreNothingChanged, ex);
        }

        if (plan.Modified.Count > 0)
        {
            log($"Nothing removed: changed since they were added: {string.Join(", ", plan.Modified)}");
            return new RestoreResult(Array.Empty<string>(), plan.Modified, plan.Missing);
        }

        if (plan.KeptLocale.Count > 0)
        {
            log($"Not this tool's any more: {string.Join(", ", plan.Replaced)}; the files of the ja-JP folder stay");
        }

        var removedTemps = new List<string>();
        var aside = MoveAside(plan.Remove.Append(game.ManifestPath), removedTemps, RestoreNothingChanged, RestoreLeftBehind);
        DeleteMovedFiles(aside);
        var foldersLeft = RemoveEmptyDirectories(manifest.CreatedDirectories.Select(game.ResolveManagedPath));
        return new RestoreResult(plan.Removed.Concat(removedTemps.Select(game.ToRelative)).ToList(), Array.Empty<string>(), plan.Missing)
        {
            ChangedFonts = plan.ChangedFonts,
            SharedFonts = plan.SharedFonts.Select(f => f.Path).ToList(),
            UnknownFonts = plan.UnknownFonts,
            FoldersLeft = foldersLeft.Select(game.ToRelative).ToList(),
            KeptLocaleFiles = plan.KeptLocale,
            KeptLocaleFonts = plan.LocaleFonts,
        };
    }

    /// <summary>Without a usable manifest: removes the leftovers that can be verified as this tool's, or nothing.</summary>
    private RestoreResult RestoreLeftovers(ManifestRead read)
    {
        LeftoverScan scan;
        try
        {
            EnsureNoLinks();
            var others = ReadOtherLocales();
            if (others.Unreadable.Count > 0)
            {
                throw new PatchException(UnreadableLocales(others));
            }

            scan = ScanLeftovers(others.Fonts);
        }
        catch (Exception ex) when (ex is PatchException || GameFiles.IsFileError(ex))
        {
            throw Fail(RestoreNothingChanged, ex);
        }

        if (scan.Foreign.Count > 0)
        {
            throw new PatchException(
                RestoreNothingChanged + "\n\n日本語化の記録がなく、このツールが追加したものか確かめられないファイルがあります:\n" +
                string.Join("\n", scan.Foreign.Select(game.ToRelative)) + "\n必要なければ、手で削除してください。");
        }

        if (scan.Unreadable.Count > 0)
        {
            throw new PatchException(RestoreNothingChanged + "\n\n" + string.Join("\n", scan.Unreadable));
        }

        if (read.State == ManifestState.Missing && !scan.HasEvidence)
        {
            throw new PatchException("日本語化の記録が見つからないため、元に戻す対象がありません。");
        }

        log($"No usable record ({read.State}{(read.Problem is null ? string.Empty : ": " + read.Problem)}); removing the files this tool generated or identical to its own");
        var targets = scan.Removable.Where(p => !GameFiles.IsTemp(p)).ToList();
        var removedTemps = new List<string>();
        var aside = MoveAside(targets, removedTemps, RestoreNothingChanged, RestoreLeftBehind);
        DeleteMovedFiles(aside);

        // Without a record, an empty ja-JP folder is taken to be this tool's too.
        var foldersLeft = RemoveEmptyDirectories(new[] { game.TargetLocaleDirectory });
        return new RestoreResult(targets.Concat(removedTemps).Select(game.ToRelative).ToList(), Array.Empty<string>(), Array.Empty<string>())
        {
            SharedFonts = scan.SharedFonts.Select(game.ToRelative).ToList(),
            FoldersLeft = foldersLeft.Select(game.ToRelative).ToList(),
        };
    }

    private const string RestoreLeftBehind =
        "元に戻す処理の途中でエラーが発生しました。次のファイルは名前を変えたまま残っています（もう一度「元に戻す」を押すと削除されます）:";

    /// <summary>Decides what to do with each recorded file. Throws when a recorded file is a link or cannot be read.</summary>
    private RemovalPlan PlanRemoval(PatchManifest manifest, bool removeModifiedFiles, OtherLocales others)
    {
        if (others.Unreadable.Count > 0)
        {
            throw new PatchException(UnreadableLocales(others));
        }

        var plan = new RemovalPlan();
        var present = new List<(ManifestFile File, string Full, bool IsFont, bool Unchanged)>();
        foreach (var file in manifest.Files)
        {
            var full = game.ResolveManagedPath(file.Path);
            if (!File.Exists(full))
            {
                plan.Missing.Add(file.Path);
                continue;
            }

            var isFont = GameLocation.SamePath(Path.GetDirectoryName(full), game.FontsDirectory);
            if (isFont && !IsShippedFont(Path.GetFileName(full)))
            {
                // Not a font this tool has ever shipped: the record alone does not make it ours (it is never touched).
                plan.UnknownFonts.Add(file.Path);
                continue;
            }

            if (files.IsLink(full))
            {
                throw new PatchException(LinkRefusal(full));
            }

            present.Add((file, full, isFont, SameHash(files.Hash(full), file.Sha256)));
        }

        // Files of the ja-JP folder that are not ours any more (e.g. the official Japanese replaced them) are never removed
        // or replaced. When config.json is one of them, the language the game lists is that Japanese's: nothing in the
        // folder is removed (it may use our localizable.strings), and the fonts its config.json names stay.
        var replaced = FindReplaced(
            present.Where(f => !f.IsFont && !f.Unchanged).Select(f => f.Full).ToList(),
            IsEditOfOurs,
            () => HasUnrecordedStrings(manifest));
        plan.Replaced.AddRange(present.Where(f => replaced.Contains(f.Full)).Select(f => f.File.Path));
        var takenOver = replaced.Any(path => GameLocation.SamePath(path, game.TargetConfigPath));
        var localeFonts = new HashSet<string>(takenOver ? FontsNamedBy(game.TargetConfigPath) : Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

        foreach (var (file, full, isFont, unchanged) in present)
        {
            if (isFont)
            {
                // The fonts folder belongs to the game: a font that changed (someone else's now) or that a locale uses stays.
                if (!unchanged)
                {
                    plan.ChangedFonts.Add(file.Path);
                    continue;
                }

                var name = Path.GetFileName(full);
                if (others.Fonts.Contains(name) || localeFonts.Contains(name))
                {
                    plan.SharedFonts.Add(file);
                    if (!others.Fonts.Contains(name))
                    {
                        plan.LocaleFonts.Add(file.Path);
                    }

                    continue;
                }
            }
            else if (takenOver || replaced.Contains(full))
            {
                plan.KeptLocale.Add(file.Path);
                continue;
            }
            else if (!unchanged && !removeModifiedFiles)
            {
                plan.Modified.Add(file.Path);
                continue;
            }

            plan.Remove.Add(full);
            plan.Removed.Add(file.Path);
        }

        return plan;
    }

    /// <summary>
    /// Among the recorded files of the ja-JP folder that changed since they were added (full paths), those that are not
    /// this tool's any more: <paramref name="isEditOfOurs"/> says so (localizable.strings without the generated header), or
    /// it is config.json and the text of the folder is another Japanese's: localizable.strings is not this tool's any more,
    /// or <paramref name="hasUnrecordedStrings"/> (a text of another name that this tool did not record). Both came with that
    /// other Japanese, whatever fonts config.json names. A config.json that changed alone is the user's edit (e.g. another font).
    /// </summary>
    private List<string> FindReplaced(IReadOnlyList<string> changed, Func<string, bool> isEditOfOurs, Func<bool> hasUnrecordedStrings)
    {
        var replaced = changed.Where(path => !isEditOfOurs(path)).ToList();
        var config = changed.Where(path => GameLocation.SamePath(path, game.TargetConfigPath) && !replaced.Contains(path)).ToList();
        if (config.Count > 0 && (replaced.Any(path => GameLocation.SamePath(path, game.TargetStringsPath)) || hasUnrecordedStrings()))
        {
            replaced.AddRange(config);
        }

        return replaced;
    }

    /// <summary>
    /// For a recorded file of the ja-JP folder that changed since it was added: true while it is still recognizably this
    /// tool's file (edited by the user): localizable.strings that keeps this tool's generated header, or any other file
    /// (config.json is judged with the text of the folder: see <see cref="FindReplaced"/>). False when it is not this
    /// tool's any more (another Japanese replaced it). Throws <see cref="FileOperationException"/> when it cannot be read.
    /// </summary>
    private bool IsEditOfOurs(string path)
    {
        if (!GameLocation.SamePath(path, game.TargetStringsPath))
        {
            return true;
        }

        try
        {
            return IsGeneratedStrings(path);
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            throw files.Fail(ex, path);
        }
    }

    /// <summary>
    /// True when the ja-JP folder has a *.strings file that the manifest does not list (the game reads every one of them).
    /// Throws <see cref="FileOperationException"/> when the folder cannot be listed.
    /// </summary>
    private bool HasUnrecordedStrings(PatchManifest manifest)
    {
        var recorded = manifest.Files.Select(f => game.ResolveManagedPath(f.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Directory.Exists(game.TargetLocaleDirectory)
            && EnumerateEntries(game.TargetLocaleDirectory).Any(path =>
                path.EndsWith(".strings", StringComparison.OrdinalIgnoreCase) && File.Exists(path) && !recorded.Contains(path));
    }

    /// <summary>The font files a config.json names (none when there is no such file). Throws <see cref="FileOperationException"/>.</summary>
    private IReadOnlyList<string> FontsNamedBy(string configPath)
    {
        try
        {
            return LocaleConfig.Read(configPath)?.FontFiles ?? Array.Empty<string>();
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            throw files.Fail(ex, configPath);
        }
    }

    private string UnreadableLocales(OtherLocales others) =>
        "他の言語の設定ファイルを読み取れないため、フォントが使われているか確かめられません:\n" +
        string.Join("\n", others.Unreadable.Select(game.ToRelative));

    /// <summary>
    /// Deletes our leftover temporary files, then moves the files aside (config.json first, the manifest last). When a file
    /// cannot be moved (e.g. it is open in another program), everything moved so far is put back and the error is thrown.
    /// Putting back, config.json comes last and only when everything else is back, so that the game never lists the
    /// language without its text or fonts.
    /// </summary>
    private MovedAside MoveAside(IEnumerable<string> paths, List<string> removedTemps, string nothingChanged, string leftBehind)
    {
        var aside = new MovedAside(files, putBackLast: game.TargetConfigPath);
        try
        {
            foreach (var temp in files.FindTempFiles())
            {
                files.DeleteFile(temp);
                removedTemps.Add(temp);
                log($"Removed {temp}");
            }

            foreach (var path in InRemovalOrder(paths))
            {
                aside.Move(path);
            }

            return aside;
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            log($"Could not move every file aside; putting them back: {Describe(ex)}");
            var notPutBack = aside.PutBack();
            throw notPutBack.Count == 0
                ? Fail(nothingChanged, ex)
                : Fail(leftBehind + "\n" + string.Join("\n", notPutBack.Select(game.ToRelative)), ex);
        }
    }

    private void DeleteMovedFiles(MovedAside aside)
    {
        var notDeleted = aside.Delete();
        if (notDeleted.Count > 0)
        {
            throw new PatchException(
                "元に戻す処理の途中でエラーが発生しました。次のファイルを削除できませんでした（もう一度「元に戻す」を押すと削除されます）:\n" +
                string.Join("\n", notDeleted.Select(game.ToRelative)));
        }
    }

    // config.json first, so that the game never lists a half-removed language; the manifest last, so that an interruption leaves a record.
    private IEnumerable<string> InRemovalOrder(IEnumerable<string> paths) =>
        paths.OrderBy(RemovalRank).ThenBy(p => p, StringComparer.OrdinalIgnoreCase);

    private int RemovalRank(string path) =>
        GameLocation.SamePath(path, game.TargetConfigPath) ? 0
        : GameLocation.SamePath(path, game.ManifestPath) ? 3
        : GameLocation.SamePath(Path.GetDirectoryName(path), game.TargetLocaleDirectory) ? 1
        : 2;

    /// <summary>
    /// Removes the folders this tool created once they are empty, the last created first. Returns the folders that could
    /// not be removed although nothing is left in them (a folder with someone else's files in it simply stays).
    /// </summary>
    private List<string> RemoveEmptyDirectories(IEnumerable<string> directories) =>
        directories.Reverse().Where(dir => !files.TryRemoveEmptyDirectory(dir)).ToList();

    // ---- Reapply ----

    /// <summary>
    /// What would be in the way of a new installation once the files in <paramref name="replaced"/> are gone (full paths).
    /// Throws for a file that cannot be read.
    /// </summary>
    private InstallConflicts FindInstallConflicts(IReadOnlySet<string> replaced, OtherLocales others)
    {
        var foreign = new List<string>();
        if (Directory.Exists(game.TargetLocaleDirectory))
        {
            foreign.AddRange(EnumerateEntries(game.TargetLocaleDirectory)
                .Where(p => !replaced.Contains(p) && !(GameFiles.IsTemp(p) && File.Exists(p))));
        }

        var fonts = new List<string>();
        foreach (var name in payload.Fonts.Keys.Order(StringComparer.Ordinal))
        {
            var path = Path.Combine(game.FontsDirectory, name);
            if (!replaced.Contains(path)
                && (Directory.Exists(path) || (File.Exists(path) && !SameHash(files.Hash(path), PayloadFontHash(name)))))
            {
                fonts.Add(path);
            }
        }

        return new InstallConflicts(foreign, fonts, others.Japanese);
    }

    /// <summary>Why a reapply refuses for these conflicts (nothing when there is none).</summary>
    private List<string> ConflictMessages(InstallConflicts conflicts)
    {
        var messages = new List<string>();
        if (conflicts.Foreign.Count > 0)
        {
            messages.Add($"locales/{GameConstants.TargetLocale} フォルダに、このツールの記録にないファイルがあります（移動するか削除してください）:");
            messages.AddRange(conflicts.Foreign.Select(game.ToRelative));
        }

        messages.AddRange(conflicts.Fonts.Select(path => $"フォント {Path.GetFileName(path)} が既にあります。"));
        messages.AddRange(conflicts.OtherJapanese.Select(OtherJapaneseDetail));
        return messages;
    }

    private sealed record PlannedFile(string Path, byte[] Data);

    /// <summary>
    /// What is in the way of a new installation (full paths): entries of the ja-JP folder that are not to be replaced,
    /// fonts named like ours that are not ours, and other Japanese locale folders.
    /// </summary>
    private sealed record InstallConflicts(IReadOnlyList<string> Foreign, IReadOnlyList<string> Fonts, IReadOnlyList<string> OtherJapanese);

    private sealed record InstallPlan(IReadOnlyList<PlannedFile> Files, PatchManifest Manifest, MergeResult Merged);

    private sealed class RemovalPlan
    {
        /// <summary>Full paths of the recorded files to remove.</summary>
        public List<string> Remove { get; } = new();

        /// <summary>The same files, as recorded.</summary>
        public List<string> Removed { get; } = new();

        /// <summary>Files in the ja-JP folder that changed since they were added.</summary>
        public List<string> Modified { get; } = new();

        public List<string> Missing { get; } = new();

        /// <summary>Fonts that changed since they were added: never removed.</summary>
        public List<string> ChangedFonts { get; } = new();

        /// <summary>
        /// The records of fonts that another locale's config.json uses, or that the config.json another Japanese left in the
        /// ja-JP folder uses: never removed (a reapply keeps them recorded).
        /// </summary>
        public List<ManifestFile> SharedFonts { get; } = new();

        /// <summary>Of <see cref="SharedFonts"/>, the fonts (as recorded) that only that other Japanese in the ja-JP folder uses.</summary>
        public List<string> LocaleFonts { get; } = new();

        /// <summary>Recorded fonts that this tool has never shipped: never removed, and not recorded again by a reapply.</summary>
        public List<string> UnknownFonts { get; } = new();

        /// <summary>
        /// Recorded files of the ja-JP folder that another Japanese replaced (see <see cref="FindReplaced"/>): never removed,
        /// and a reapply refuses while there is one.
        /// </summary>
        public List<string> Replaced { get; } = new();

        /// <summary>
        /// The recorded files of the ja-JP folder that stay because of them: the replaced ones, and every one when config.json
        /// was replaced (the language the game lists is that other Japanese's, which may use our files).
        /// </summary>
        public List<string> KeptLocale { get; } = new();
    }

    private sealed class InstallFailedException(Exception cause, IReadOnlyList<string> notRemoved, IReadOnlyList<string> foldersLeft)
        : Exception(cause.Message, cause)
    {
        public Exception Cause => InnerException!;

        /// <summary>Files the rollback could not delete or kept (relative to the game folder).</summary>
        public IReadOnlyList<string> NotRemoved { get; } = notRemoved;

        /// <summary>True when config.json could not be deleted: the files written before it were kept with it.</summary>
        public bool ConfigStays { get; init; }

        /// <summary>Folders the installation created that the rollback could not remove although they are empty (relative).</summary>
        public IReadOnlyList<string> FoldersLeft { get; } = foldersLeft;
    }
}
