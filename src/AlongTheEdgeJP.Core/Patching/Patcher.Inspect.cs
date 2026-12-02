namespace AlongTheEdgeJP.Core.Patching;

public sealed partial class Patcher
{
    /// <summary>
    /// Reports the state of the game folder without changing anything. Never throws for I/O problems: a file that cannot be
    /// read becomes a detail (and the status Damaged).
    /// </summary>
    public PatchInspection Inspect()
    {
        try
        {
            var others = ReadOtherLocales();
            var notes = CollectNotes(others);
            var read = ManifestReader.Read(game);
            var inspection = read.State switch
            {
                ManifestState.Valid => InspectInstalled(read.Manifest!, notes),
                ManifestState.NewerFormat => new PatchInspection(
                    PatchStatus.Conflict,
                    null,
                    [$"より新しいバージョンのツールで日本語化されています（記録の形式 {read.Format}）。そのバージョン以降のツールを使ってください。", .. notes],
                    false,
                    false)
                {
                    InstalledByNewerVersion = true,
                },
                ManifestState.Unreadable => new PatchInspection(
                    PatchStatus.Damaged,
                    null,
                    [$"日本語化の記録ファイルを読み取れません（{files.Fail(read.Error!, game.ManifestPath).Summary}）。", .. notes],
                    false,
                    false),
                _ => InspectWithoutManifest(read, others, notes),
            };
            inspection = inspection with { OtherJapaneseLocales = others.Japanese.Select(game.ToRelative).ToList() };
            if (inspection.Status == PatchStatus.NotApplied)
            {
                // What Apply checks before writing anything (it refuses in any other state anyway).
                return inspection with { ApplyBlockers = [.. LinkBlockers(), .. EnglishBlockers()] };
            }

            return inspection.Manifest is not null || inspection.Leftovers.Count > 0 ? WithBlockers(inspection, others) : inspection;
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            log($"Inspect failed: {Describe(ex)}");
            return new PatchInspection(PatchStatus.Damaged, null, new[] { "状態を確認できませんでした: " + files.Fail(ex, null).Summary }, false, false);
        }
    }

    private PatchInspection InspectInstalled(PatchManifest manifest, List<string> notes)
    {
        var problems = new List<string>();
        if (manifest.InProgress)
        {
            problems.Add("前回の日本語化が途中で中断されています。");
        }

        // The recorded files with a problem, in the order of the record; changed files of the ja-JP folder may have been
        // replaced by another Japanese (checked below).
        var found = new List<(string Recorded, string Full, string Problem, bool ChangedLocaleFile)>();
        foreach (var file in manifest.Files)
        {
            var full = game.ResolveManagedPath(file.Path);
            try
            {
                if (!File.Exists(full))
                {
                    found.Add((file.Path, full, $"見つかりません: {file.Path}", false));
                }
                else if (!SameHash(FileHash.Sha256File(full), file.Sha256))
                {
                    var inLocale = GameLocation.SamePath(Path.GetDirectoryName(full), game.TargetLocaleDirectory);
                    found.Add((file.Path, full, $"変更されています: {file.Path}", inLocale));
                }
            }
            catch (Exception ex) when (GameFiles.IsFileError(ex))
            {
                found.Add((file.Path, full, $"読み取れません: {file.Path}（{files.Fail(ex, full).Summary}）", false));
            }
        }

        var unreadable = new List<string>();
        var replaced = FindReplaced(
            found.Where(f => f.ChangedLocaleFile).Select(f => f.Full).ToList(),
            path =>
            {
                try
                {
                    return IsEditOfOurs(path);
                }
                catch (FileOperationException ex)
                {
                    unreadable.Add($"読み取れません: {game.ToRelative(path)}（{ex.Summary}）");
                    return true;
                }
            },
            () =>
            {
                try
                {
                    return HasUnrecordedStrings(manifest);
                }
                catch (FileOperationException ex)
                {
                    unreadable.Add($"読み取れません: {game.ToRelative(game.TargetLocaleDirectory)}（{ex.Summary}）");
                    return false;
                }
            });

        var newerVersion = PatchVersion.Compare(manifest.Version, payload.Version) > 0;
        var versionNote = $"より新しいバージョン v{manifest.Version} で日本語化されています（このツールは v{payload.Version}）。";
        if (replaced.Count > 0)
        {
            // Another Japanese (maybe the official one) is in the ja-JP folder now: never offer to repair (that would
            // replace it). Restore can still remove the record and this tool's fonts that nothing uses.
            var replacedFiles = found.Where(f => replaced.Contains(f.Full)).Select(f => f.Recorded).ToList();
            List<string> conflictDetails =
            [
                ReplacedNote,
                .. replacedFiles.Select(f => $"このツールのものではないファイル: {f}"),
                .. problems,
                .. found.Where(f => !replaced.Contains(f.Full)).Select(f => f.Problem),
                .. unreadable,
            ];
            if (newerVersion)
            {
                conflictDetails.Add(versionNote);
            }

            return new PatchInspection(PatchStatus.Conflict, manifest, [.. conflictDetails, .. notes], false, false)
            {
                ReplacedFiles = replacedFiles,
                InstalledByNewerVersion = newerVersion,
            };
        }

        problems.AddRange(found.Select(f => f.Problem));
        problems.AddRange(unreadable);
        if (!newerVersion)
        {
            // A newer version may name other fonts: its own check applies.
            problems.AddRange(FindMissingConfigFonts(manifest));
        }

        if (problems.Count > 0)
        {
            if (newerVersion)
            {
                problems.Add(versionNote);
            }

            return new PatchInspection(PatchStatus.Damaged, manifest, [.. problems, .. notes], false, false) { InstalledByNewerVersion = newerVersion };
        }

        var details = new List<string>();
        var gameUpdated = false;
        try
        {
            if (File.Exists(game.SourceStringsPath))
            {
                gameUpdated = !SameHash(FileHash.Sha256File(game.SourceStringsPath), manifest.SourceStringsSha256);
            }
            else
            {
                details.Add(MissingEnglish);
            }
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            details.Add($"読み取れません: {game.ToRelative(game.SourceStringsPath)}（{files.Fail(ex, game.SourceStringsPath).Summary}）");
        }

        if (gameUpdated)
        {
            details.Add("日本語化した後にゲームが更新されています。");
        }

        // A newer version's translation is not replaced by an older one.
        var newerTranslation = !newerVersion && !SameHash(manifest.PayloadHash, payload.ContentHash);
        if (newerVersion)
        {
            details.Add(versionNote);
        }
        else if (newerTranslation)
        {
            details.Add(manifest.Version == payload.Version
                ? "このツールの翻訳データは、適用済みのものと異なります。"
                : $"新しい翻訳 v{payload.Version} があります（適用済み: v{manifest.Version}）。");
        }

        details.AddRange(notes);
        var status = !newerVersion && (gameUpdated || newerTranslation) ? PatchStatus.UpdateAvailable : PatchStatus.Applied;
        return new PatchInspection(status, manifest, details, gameUpdated, newerTranslation) { InstalledByNewerVersion = newerVersion };
    }

    /// <summary>
    /// Adds why Restore and Reapply would refuse in this state (<see cref="PatchInspection.RestoreBlockers"/>,
    /// <see cref="PatchInspection.ReapplyBlockers"/>): the checks they make before changing anything, by the same code,
    /// run without changing anything. A file that cannot be read becomes a blocker, as it makes them refuse.
    /// </summary>
    private PatchInspection WithBlockers(PatchInspection inspection, OtherLocales others)
    {
        // Both start with these (EnsureNoLinks, and the configs of the other locales: whether they use our fonts).
        var restore = LinkBlockers();
        restore.AddRange(others.Unreadable.Select(path => new Blocker(BlockerKind.Unreadable, $"読み取れません: {game.ToRelative(path)}")));
        if (inspection.Manifest is not { } manifest || restore.Count > 0)
        {
            // Without a manifest, Reapply refuses anyway (and Restore removes the leftovers, which the scan has checked).
            return inspection with { RestoreBlockers = restore, ReapplyBlockers = restore };
        }

        // Then what to do with each recorded file. Its exceptions (a recorded file that is a link or cannot be read) stop
        // both. With removeModifiedFiles, as the repair: a changed file only stops the update, in a state that is Damaged.
        RemovalPlan removal;
        try
        {
            removal = PlanRemoval(manifest, removeModifiedFiles: true, others);
        }
        catch (PatchException ex)
        {
            restore.Add(new Blocker(BlockerKind.Link, ex.Message));
            return inspection with { RestoreBlockers = restore, ReapplyBlockers = restore };
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            restore.Add(UnreadableBlocker(ex));
            return inspection with { RestoreBlockers = restore, ReapplyBlockers = restore };
        }

        // Reapply only: what it refuses to replace, what would be in the way, and the English text it is made from.
        var reapply = new List<Blocker>();
        reapply.AddRange(removal.Replaced.Select(path => new Blocker(BlockerKind.OtherJapanese, $"このツールのものではないファイル: {path}")));
        reapply.AddRange(removal.ChangedFonts.Select(path => new Blocker(BlockerKind.InTheWay, $"変更されています: {path}", path)));
        try
        {
            // As Reapply: what it moves aside is not in the way. The files another Japanese replaced and the changed fonts
            // (that stop it already, before it looks for anything in the way) are not either: the files of another
            // Japanese are never to be moved or deleted on this tool's advice, and a changed font is named once.
            var installed = new HashSet<string>(removal.Remove, StringComparer.OrdinalIgnoreCase) { game.ManifestPath };
            installed.UnionWith(removal.KeptLocale.Select(game.ResolveManagedPath));
            installed.UnionWith(removal.ChangedFonts.Select(game.ResolveManagedPath));
            var conflicts = FindInstallConflicts(installed, others);
            reapply.AddRange(conflicts.Foreign.Select(game.ToRelative).Select(path => new Blocker(BlockerKind.InTheWay, $"このツールの記録にないファイル: {path}", path)));
            reapply.AddRange(conflicts.Fonts.Select(path => new Blocker(BlockerKind.InTheWay, $"フォント {Path.GetFileName(path)} が既にあります。", game.ToRelative(path))));
            reapply.AddRange(conflicts.OtherJapanese.Select(folder => new Blocker(BlockerKind.OtherJapanese, OtherJapaneseDetail(folder))));
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            reapply.Add(UnreadableBlocker(ex));
        }

        reapply.AddRange(EnglishBlockers());
        return inspection with { ReapplyBlockers = reapply };
    }

    /// <summary>
    /// What EnsureNoLinks refuses (a junction or symbolic link among the folders this tool writes to, or the manifest), found
    /// without changing anything. Apply, Restore and Reapply all start with that check.
    /// </summary>
    private List<Blocker> LinkBlockers()
    {
        var blockers = new List<Blocker>();
        foreach (var path in game.ManagedFolders.Append(game.ManifestPath))
        {
            try
            {
                if (files.IsLink(path))
                {
                    blockers.Add(new Blocker(BlockerKind.Link, LinkNote(path)));
                }
            }
            catch (FileOperationException ex)
            {
                blockers.Add(new Blocker(BlockerKind.Unreadable, $"読み取れません: {game.ToRelative(path)}（{ex.Summary}）"));
            }
        }

        return blockers;
    }

    /// <summary>
    /// Why a new installation could not be made from the game's English text, read and parsed as BuildPlan does (Apply and
    /// Reapply): it is missing, cannot be read now, or has no entry.
    /// </summary>
    private List<Blocker> EnglishBlockers()
    {
        if (!File.Exists(game.SourceStringsPath))
        {
            return [new Blocker(BlockerKind.MissingEnglish, MissingEnglish)];
        }

        try
        {
            // Read as BuildPlan reads it (File.ReadAllBytes shares reading only).
            var english = Strings.StringsFile.Parse(DecodeText(files.ReadAllBytes(game.SourceStringsPath)));
            return english.Count == 0 ? [new Blocker(BlockerKind.MissingEnglish, EmptyEnglish)] : [];
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            return [new Blocker(BlockerKind.Unreadable, $"読み取れません: {game.ToRelative(game.SourceStringsPath)}（{files.Fail(ex, game.SourceStringsPath).Summary}）")];
        }
    }

    /// <summary>A file that could not be read stops the operation: the first line of the message, and the file it is about.</summary>
    private Blocker UnreadableBlocker(Exception ex)
    {
        var failure = files.Fail(ex, null);
        return new Blocker(BlockerKind.Unreadable, failure.Message.Split('\n')[0], failure.Path is { } path ? game.ToRelative(path) : null);
    }

    /// <summary>
    /// The fonts that the config.json in the ja-JP folder names (the one the game uses: that of the version that applied,
    /// which may name other fonts than this version ships) that are missing although they are not recorded (an identical
    /// font that was there before is not recorded, so that a restore leaves it): without one, the game shows the Japanese
    /// in a font without Japanese characters. A repair writes this version's fonts and records them. Recorded fonts, and
    /// config.json itself, are checked with the other recorded files.
    /// </summary>
    private List<string> FindMissingConfigFonts(PatchManifest manifest)
    {
        IReadOnlyList<string> named;
        try
        {
            named = LocaleConfig.Read(game.TargetConfigPath)?.FontFiles ?? Array.Empty<string>();
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            return new List<string>(); // config.json is a recorded file: that it cannot be read is reported with them
        }

        var recorded = manifest.Files.Select(f => game.ResolveManagedPath(f.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return named
            .Where(GameLocation.IsFontFileName)
            .Select(name => Path.Combine(game.FontsDirectory, name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(path => !recorded.Contains(path) && !File.Exists(path))
            .Select(path => $"見つかりません: {game.ToRelative(path)}")
            .ToList();
    }

    private PatchInspection InspectWithoutManifest(ManifestRead read, OtherLocales others, List<string> notes)
    {
        var scan = ScanLeftovers(others.Fonts);
        var details = new List<string>();
        if (read.State == ManifestState.Invalid)
        {
            details.Add($"日本語化の記録ファイルを読み込めません（{read.Problem}）。");
        }

        if (scan.Foreign.Count > 0)
        {
            return new PatchInspection(PatchStatus.Conflict, null, [.. details, .. scan.ConflictDetails, .. notes], false, false)
            {
                ForeignFiles = scan.Foreign.Select(game.ToRelative).ToList(),
            };
        }

        if (scan.Unreadable.Count > 0)
        {
            return new PatchInspection(PatchStatus.Damaged, null, [.. details, .. scan.Unreadable, .. notes], false, false);
        }

        if (read.State == ManifestState.Invalid || scan.HasEvidence)
        {
            if (read.State == ManifestState.Missing)
            {
                details.Add("日本語化の記録ファイルがありません。");
            }

            // Without a record, nothing tells that this tool added them (an identical font may have been there before).
            details.Add($"このツールが生成したファイルや、このツールのものと同じ内容のファイルが残っています（{scan.Removable.Count} 件）。");
            return new PatchInspection(PatchStatus.Damaged, null, [.. details, .. notes], false, false)
            {
                Leftovers = scan.Removable.Select(game.ToRelative).ToList(),
            };
        }

        // Another Japanese (maybe the official one): this tool does not add a second one. It is not "in the way" to be
        // removed, so it is reported in OtherJapaneseLocales, never in ForeignFiles.
        return new PatchInspection(others.Japanese.Count > 0 ? PatchStatus.Conflict : PatchStatus.NotApplied, null, notes, false, false);
    }

    /// <summary>
    /// Sorts what is in the ja-JP folder and the fonts named like ours into files verifiably this tool's and files that are
    /// not (or cannot be read). Verified: config.json and fonts identical to ours, localizable.strings with our generated
    /// header, our temporary files and the manifest file itself. Links are never ours.
    /// </summary>
    private LeftoverScan ScanLeftovers(IReadOnlySet<string> fontsInUse)
    {
        var scan = new LeftoverScan();
        var folder = game.TargetLocaleDirectory;
        if (File.Exists(folder))
        {
            scan.Foreign.Add(folder);
            scan.ConflictDetails.Add($"locales/{GameConstants.TargetLocale} という名前のファイルがあります。");
        }
        else if (Directory.Exists(folder))
        {
            var foreign = new List<string>();
            foreach (var entry in EnumerateEntries(folder))
            {
                try
                {
                    if (IsOurs(entry))
                    {
                        scan.Removable.Add(entry);
                        scan.HasEvidence = true;
                    }
                    else
                    {
                        foreign.Add(entry);
                    }
                }
                catch (Exception ex) when (GameFiles.IsFileError(ex))
                {
                    scan.Unreadable.Add($"読み取れません: {game.ToRelative(entry)}（{files.Fail(ex, entry).Summary}）");
                }
            }

            if (foreign.Count > 0)
            {
                scan.Foreign.AddRange(foreign);
                scan.ConflictDetails.Add($"locales/{GameConstants.TargetLocale} フォルダが既にあります（公式の日本語、または別の日本語化の可能性があります）。");
                scan.ConflictDetails.AddRange(foreign.Select(f => $"このツールの記録にないファイル: {game.ToRelative(f)}"));
            }
        }

        if (!Directory.Exists(game.FontsDirectory))
        {
            return scan;
        }

        foreach (var name in payload.Fonts.Keys.Order(StringComparer.Ordinal))
        {
            var path = Path.Combine(game.FontsDirectory, name);
            try
            {
                if (Directory.Exists(path) || files.IsLink(path) || (File.Exists(path) && !SameHash(FileHash.Sha256File(path), PayloadFontHash(name))))
                {
                    scan.Foreign.Add(path);
                    scan.ConflictDetails.Add($"フォント {name} が既にあります。");
                }
                else if (File.Exists(path))
                {
                    // The same font as ours: not in the way by itself; removed with the other leftovers unless another locale uses it.
                    (fontsInUse.Contains(name) ? scan.SharedFonts : scan.Removable).Add(path);
                }
            }
            catch (Exception ex) when (GameFiles.IsFileError(ex))
            {
                scan.Unreadable.Add($"読み取れません: {game.ToRelative(path)}（{files.Fail(ex, path).Summary}）");
            }
        }

        foreach (var temp in EnumerateEntries(game.FontsDirectory).Where(p => GameFiles.IsTemp(p) && File.Exists(p)))
        {
            scan.Removable.Add(temp);
            scan.HasEvidence = true;
        }

        return scan;
    }

    /// <summary>True when an entry of the ja-JP folder can be verified as this tool's.</summary>
    private bool IsOurs(string path)
    {
        if (!File.Exists(path) || files.IsLink(path))
        {
            return false;
        }

        var name = Path.GetFileName(path);
        if (GameFiles.IsTemp(path) || name.Equals(GameConstants.ManifestFileName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (name.Equals(GameConstants.LocaleConfigFileName, StringComparison.OrdinalIgnoreCase))
        {
            return File.ReadAllBytes(path).AsSpan().SequenceEqual(Strings.StringsFile.Encoding.GetBytes(payload.LocaleConfigText));
        }

        return name.Equals(GameConstants.StringsFileName, StringComparison.OrdinalIgnoreCase) && IsGeneratedStrings(path);
    }

    /// <summary>The other locales: Japanese ones besides ours, the fonts their config.json files name, and configs that could not be read.</summary>
    private OtherLocales ReadOtherLocales()
    {
        var japanese = new List<string>();
        var fonts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unreadable = new List<string>();
        if (Directory.Exists(game.LocalesDirectory))
        {
            foreach (var folder in EnumerateEntries(game.LocalesDirectory).Where(Directory.Exists))
            {
                if (GameLocation.SamePath(folder, game.TargetLocaleDirectory))
                {
                    continue;
                }

                var path = Path.Combine(folder, GameConstants.LocaleConfigFileName);
                try
                {
                    if (LocaleConfig.Read(path) is not { } config)
                    {
                        continue;
                    }

                    if (config.IsJapanese)
                    {
                        japanese.Add(folder);
                    }

                    fonts.UnionWith(config.FontFiles);
                }
                catch (Exception ex) when (GameFiles.IsFileError(ex))
                {
                    log($"Could not read {path}: {Describe(ex)}");
                    unreadable.Add(path);
                }
            }
        }

        return new OtherLocales(japanese, fonts, unreadable);
    }

    /// <summary>Things worth telling in any state: other Japanese locales, links, unreadable configs, font settings the game added.</summary>
    private List<string> CollectNotes(OtherLocales others)
    {
        var notes = others.Japanese.Select(OtherJapaneseDetail).ToList();
        notes.AddRange(others.Unreadable.Select(p => $"読み取れません: {game.ToRelative(p)}"));
        foreach (var folder in game.ManagedFolders.Where(files.IsLink))
        {
            notes.Add(LinkNote(folder));
        }

        try
        {
            if (LocaleConfig.Read(game.SourceConfigPath) is { } english)
            {
                var ours = LocaleConfig.Parse(payload.LocaleConfigText).FontIdentifiers.ToHashSet(StringComparer.Ordinal);
                var missing = english.FontIdentifiers.Where(id => !ours.Contains(id)).Distinct(StringComparer.Ordinal).ToList();
                if (missing.Count > 0)
                {
                    notes.Add($"ゲームのフォントの指定（{string.Join("、", missing)}）が、日本語の設定にありません。ゲームの更新で増えた可能性があります。");
                }
            }
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            notes.Add($"読み取れません: {game.ToRelative(game.SourceConfigPath)}（{files.Fail(ex, game.SourceConfigPath).Summary}）");
        }

        return notes;
    }

    private string LinkNote(string path) =>
        $"ゲームのフォルダの中にジャンクションまたはシンボリックリンクがあります（このツールでは変更できません）: {game.ToRelative(path)}";

    private string OtherJapaneseDetail(string folder) =>
        $"別の日本語（{game.ToRelative(folder)}）があります（公式の日本語、または別の日本語化の可能性があります）。";

    private List<string> EnumerateEntries(string folder)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(folder).Order(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            throw files.Fail(ex, folder);
        }
    }

    private sealed record OtherLocales(IReadOnlyList<string> Japanese, IReadOnlySet<string> Fonts, IReadOnlyList<string> Unreadable);

    private sealed class LeftoverScan
    {
        /// <summary>Full paths verified as this tool's, which Restore removes.</summary>
        public List<string> Removable { get; } = new();

        /// <summary>Fonts identical to ours that another locale uses: never removed.</summary>
        public List<string> SharedFonts { get; } = new();

        /// <summary>Full paths of what is not (verifiably) this tool's.</summary>
        public List<string> Foreign { get; } = new();

        public List<string> ConflictDetails { get; } = new();

        /// <summary>Details about files that could not be read.</summary>
        public List<string> Unreadable { get; } = new();

        /// <summary>Something of ours besides identical fonts (which alone are not in the way).</summary>
        public bool HasEvidence { get; set; }
    }
}
