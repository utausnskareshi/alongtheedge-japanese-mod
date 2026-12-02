using AlongTheEdgeJP.Core;
using AlongTheEdgeJP.Core.Patching;

namespace AlongTheEdgeJP;

/// <summary>What the main button does.</summary>
internal enum MainAction
{
    /// <summary>No button yet (the first check is running).</summary>
    None,
    Apply,
    Restore,
    Recheck,
}

/// <summary>What the link under the main button does.</summary>
internal enum SecondaryAction
{
    None,
    Reapply,
    Repair,
}

internal enum StatusTone
{
    Normal,
    Good,
    Warning,
    Error,
}

/// <summary>
/// What the window shows for a state of the game folder. Kept free of WinForms so that every state is unit-tested
/// (the test project compiles this file directly).
/// </summary>
/// <param name="Status">The status line.</param>
/// <param name="Tone">Color of the status line.</param>
/// <param name="Guidance">What the user can do now (always shown in full, above the details).</param>
/// <param name="Details">Lines for the scrollable details box (paths shortened, long lists cut with 「ほか N 件」).</param>
/// <param name="Main">The main button.</param>
/// <param name="MainEnabled">False while the game runs, or when this tool cannot change anything.</param>
/// <param name="Secondary">The link under the main button.</param>
internal sealed record StatusView(
    string Status,
    StatusTone Tone,
    string Guidance,
    IReadOnlyList<string> Details,
    MainAction Main,
    bool MainEnabled,
    SecondaryAction Secondary)
{
    /// <summary>The details box shows at most this many lines (the last one says how many more there are).</summary>
    public const int MaxDetailLines = 40;

    /// <summary>A file list in a dialog shows at most this many files.</summary>
    public const int MaxDialogFiles = 15;

    /// <summary>
    /// The guidance gives the reasons why an operation cannot be done now up to this many lines; more would push the details
    /// out of the window, so they are then the first lines of the details (and the guidance says to look there).
    /// </summary>
    public const int MaxGuidanceReasons = 2;

    public const string CheckingText = "状態を確認しています…";

    /// <summary>Where the files named in the details are, as the user sees it in Explorer.</summary>
    public const string FilesLocation = @"ゲームのフォルダの Along-the-Edge_Data\StreamingAssets";

    public const string PlayHint = "ゲームを起動し、Options（オプション）→ Language（言語）で「日本語」を選んでください。";

    private const string BusyGuidance = "完了するまでお待ちください（処理中はこのウィンドウを閉じられません）。";

    private const string SeeDetails = "理由と対処は、下の詳細を参照してください。";

    private const string LeftoversIntro = "日本語化の記録がないか壊れているため、このままでは日本語化できません。";

    private const string ReplacedIntro =
        $"locales/{GameConstants.TargetLocale} のファイルが、このツールのものではないもの（公式の日本語、または別の日本語化の可能性があります）に置き換えられています。" +
        "その日本語を消さないよう、このツールでは修復・再適用しません。";

    private const string ReplacedLead = "次のファイルは、公式の日本語、または別の日本語化のものに置き換えられています（このツールのものではありません）:\n";

    // What a restore removes when another Japanese replaced files of ours: all of the folder stays when its config.json was
    // replaced (the game lists that Japanese), otherwise only the replaced files stay.
    private const string ReplacedFolderStays = $"locales/{GameConstants.TargetLocale} のファイルはすべて残し、このツールの記録と、使われていないこのツールのフォントだけを削除します。";
    private const string ReplacedFilesStay = "このツールの記録と、残りのこのツールのファイル（使われているフォントを除く）を削除します。";

    // Only the text was replaced: the game lists that Japanese through our config.json, which a restore removes.
    private const string ReplacedTextOnlyNote =
        "このツールの config.json（ゲームの言語の一覧に日本語を出すファイル）とフォント（他の言語が使うものを除く）は、元に戻すとなくなるため、" +
        "置き換えられたファイルだけでは、ゲームで日本語を選べなくなります。";

    private static readonly string[] DataPrefixes = { "Along-the-Edge_Data/StreamingAssets/", @"Along-the-Edge_Data\StreamingAssets\" };

    /// <summary>Before the first check has finished.</summary>
    public static StatusView Checking { get; } =
        new(CheckingText, StatusTone.Normal, string.Empty, Array.Empty<string>(), MainAction.None, false, SecondaryAction.None);

    /// <summary>Color of the guidance (it warns while the game runs).</summary>
    public StatusTone GuidanceTone { get; init; } = StatusTone.Normal;

    public string MainText => Main switch
    {
        MainAction.Apply => "日本語化する",
        MainAction.Restore => "元に戻す",
        MainAction.Recheck => "再確認する",
        _ => string.Empty,
    };

    public string SecondaryText => Secondary switch
    {
        SecondaryAction.Reapply => "再適用する",
        SecondaryAction.Repair => "修復する",
        _ => string.Empty,
    };

    /// <summary>The view for an inspection; <paramref name="gameRunning"/> disables everything that changes files.</summary>
    public static StatusView From(PatchInspection inspection, bool gameRunning, string toolVersion)
    {
        var view = ForState(inspection, toolVersion);
        if (!gameRunning)
        {
            return view;
        }

        string guidance;
        if (!view.MainEnabled)
        {
            // This tool keeps the button disabled anyway (e.g. a record of a newer format): closing the game would not
            // make it usable, so the view's own guidance stays.
            guidance = "Along the Edge が起動中です。\n" + view.Guidance;
        }
        else if (view.Main is MainAction.Apply or MainAction.Restore)
        {
            // The link too (e.g. 「再適用する」, which the state recommends): naming only 「元に戻す」 would read as advice to remove.
            var buttons = view.Secondary == SecondaryAction.None ? $"「{view.MainText}」" : $"「{view.SecondaryText}」「{view.MainText}」";
            guidance = $"Along the Edge が起動中です。ゲームを終了すると{buttons}を押せるようになります。";
        }
        else
        {
            guidance = "Along the Edge が起動中です。ゲームを終了してから操作してください。";
        }

        return view with
        {
            Guidance = guidance,
            GuidanceTone = StatusTone.Warning,
            MainEnabled = view.MainEnabled && view.Main == MainAction.Recheck,
            Secondary = SecondaryAction.None,
        };
    }

    /// <summary>While an operation changes files: the same view with the buttons disabled.</summary>
    public StatusView ForBusy(string text) =>
        this with
        {
            Status = text,
            Tone = StatusTone.Normal,
            Guidance = BusyGuidance,
            GuidanceTone = StatusTone.Normal,
            MainEnabled = false,
            Secondary = SecondaryAction.None,
        };

    /// <summary>While the user's re-check runs: the same view with the buttons disabled.</summary>
    public StatusView ForChecking() =>
        this with
        {
            Status = CheckingText,
            Tone = StatusTone.Normal,
            GuidanceTone = StatusTone.Normal,
            MainEnabled = false,
            Secondary = SecondaryAction.None,
        };

    /// <summary>A path or message with the long common prefix removed (paths are then relative to StreamingAssets).</summary>
    public static string Shorten(string text)
    {
        foreach (var prefix in DataPrefixes)
        {
            text = text.Replace(prefix, string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        return text;
    }

    /// <summary>Files for a dialog: one per line, shortened, at most <see cref="MaxDialogFiles"/>.</summary>
    public static string FileList(IReadOnlyCollection<string> files)
    {
        var lines = files.Take(MaxDialogFiles).Select(f => "・" + Shorten(f)).ToList();
        if (files.Count > MaxDialogFiles)
        {
            lines.Add($"ほか {files.Count - MaxDialogFiles} 件");
        }

        return string.Join("\n", lines);
    }

    /// <summary>The message after a successful apply or reapply.</summary>
    public static string ApplyDoneMessage(ApplyResult result, bool again)
    {
        var filled = result.FilledFromSource > 0
            ? $"\n\n※ 未翻訳の {result.FilledFromSource} 件は、お使いのゲームの英語で表示されます。"
            : string.Empty;
        return (again ? "日本語化し直しました。" : "日本語化が完了しました。") + "\n\n" + PlayHint + filled;
    }

    /// <summary>The confirmation before 「元に戻す」 for the state the window shows (null: not checked yet).</summary>
    public static string RestoreQuestion(PatchInspection? inspection)
    {
        if (inspection is { Manifest: null, Leftovers.Count: > 0 })
        {
            // Without a record, nothing tells that this tool added them: they are what it generates or identical to its own.
            return "日本語化の記録がないため、次のファイル（このツールが生成したファイルと、このツールのものと同じ内容のファイル）を削除します。よろしいですか？\n\n" +
                   FileList(inspection.Leftovers);
        }

        if (inspection is { Manifest: not null, ReplacedFiles.Count: > 0 })
        {
            return NamesLocaleConfig(inspection.ReplacedFiles)
                ? "日本語化を元に戻しますか？\n\n" + ReplacedLead + FileList(inspection.ReplacedFiles) + "\n\n" + ReplacedFolderStays
                : "日本語化を元に戻しますか？\n\n" + ReplacedTextOnlyNote + "\n\n" + ReplacedLead + FileList(inspection.ReplacedFiles) + "\n\nこれらは残し、" + ReplacedFilesStay;
        }

        // Fonts that were there before the apply (e.g. left by a manual install) are not recorded, and a restore leaves them.
        return inspection?.Manifest is { Files: { Count: > 0 } recorded } && !recorded.Any(f => IsFont(f?.Path))
            ? "日本語化を元に戻しますか？\n\nこのツールが追加したファイル（日本語テキスト）を削除します。フォントは日本語化の前からあったため、削除せずに残します。"
            : "日本語化を元に戻しますか？\n\nこのツールが追加したファイル（日本語テキストとフォント）を削除します。";
    }

    /// <summary>The message after a successful restore; <paramref name="after"/> is the state checked right after it.</summary>
    public static string RestoreDoneMessage(RestoreResult result, PatchInspection? after)
    {
        // When the config.json of another Japanese stayed, the game keeps listing that Japanese (every file of the folder stayed).
        var otherJapaneseListed = NamesLocaleConfig(result.KeptLocaleFiles);
        var message = otherJapaneseListed
            ? $"元に戻しました。\n\nlocales/{GameConstants.TargetLocale} の設定（config.json）が、公式の日本語、または別の日本語化のものに置き換えられているため、" +
              $"locales/{GameConstants.TargetLocale} のファイルはすべて残しました（ゲームの言語の一覧にも残ります）:\n" + FileList(result.KeptLocaleFiles)
            : "元に戻しました。\n\nゲームは自動的に英語で表示されます（オプションで言語を変える必要はありません）。";
        if (!otherJapaneseListed && result.KeptLocaleFiles.Count > 0)
        {
            message += "\n\n次のファイルは、公式の日本語、または別の日本語化のものに置き換えられていたため、残しました:\n" + FileList(result.KeptLocaleFiles);
        }

        // The fonts that only the Japanese left in the ja-JP folder uses are not another language's.
        var otherLocaleFonts = result.SharedFonts.Except(result.KeptLocaleFonts, StringComparer.OrdinalIgnoreCase).ToList();
        if (otherLocaleFonts.Count > 0)
        {
            message += "\n\n次のフォントは、他の言語（ゲームや MOD）が使っているため、残しました:\n" + FileList(otherLocaleFonts);
        }

        if (result.KeptLocaleFonts.Count > 0)
        {
            message += $"\n\n次のフォントは、locales/{GameConstants.TargetLocale} に残した日本語が使っているため、残しました:\n" + FileList(result.KeptLocaleFonts);
        }

        if (result.ChangedFonts.Count > 0)
        {
            message += "\n\n次のフォントは、日本語化の後に変更されているため、残しました（ゲームや他の MOD のものの可能性があります）:\n" +
                       FileList(result.ChangedFonts);
        }

        if (result.UnknownFonts.Count > 0)
        {
            message += "\n\n次のフォントは、このツールが追加したものと確認できないため、残しました:\n" + FileList(result.UnknownFonts);
        }

        if (result.FoldersLeft.Count > 0)
        {
            message += "\n\n作成した次のフォルダを削除できませんでした。必要なければ、手で削除してください:\n" + FileList(result.FoldersLeft);
        }

        // Files in the way are shown on the screen now; another Japanese locale is never one of them (it is not to be deleted),
        // and no advice to delete them is given when files of another Japanese were left in the ja-JP folder on purpose.
        if (result.KeptLocaleFiles.Count == 0 && after is { Status: PatchStatus.Conflict, InstalledByNewerVersion: false, ForeignFiles.Count: > 0 })
        {
            message += result.ChangedFonts.Count > 0
                ? "\n\n日本語化の後に変更されたフォントは、このツールでは削除しません。必要なければ、画面に表示したファイルを手で削除してください。"
                : "\n\nこのツールの記録にないファイルが残っています。必要なければ、画面に表示したファイルを手で削除してください。";
        }

        return message;
    }

    /// <summary>
    /// The dialog for an error caused by missing permissions (Core messages never advise running as administrator).
    /// Not elevated: the advice and the question whether to restart as administrator. Elevated: what else to check.
    /// </summary>
    public static string AccessDeniedMessage(string message, bool isAdministrator, string actionName) =>
        isAdministrator
            ? message + "\n\n管理者として実行していますが、アクセスできませんでした。ウイルス対策ソフトがゲームのフォルダを保護していないか、" +
              "フォルダのアクセス権が変更されていないかを確認してください。"
            : message + "\n管理者として実行すると解決する場合があります。" +
              $"\n\n管理者としてこのツールを起動し直しますか？\n（起動し直したら、もう一度「{actionName}」を押してください）";

    private static StatusView ForState(PatchInspection inspection, string toolVersion)
    {
        switch (inspection.Status)
        {
            case PatchStatus.NotApplied:
                var notApplied = new StatusView(
                    "状態：未適用（英語のまま）",
                    StatusTone.Normal,
                    "「日本語化する」を押すと、ゲームに日本語を追加します。\nゲーム本体のファイルは変更せず、日本語用のファイルを追加するだけです。",
                    DetailLines(inspection.Details),
                    MainAction.Apply,
                    true,
                    SecondaryAction.None);

                // Core would refuse: only a re-check is offered, with the reasons and what the user can do.
                return inspection.ApplyBlockers.Count == 0
                    ? notApplied
                    : Blocked(
                        notApplied with { Main = MainAction.Recheck },
                        inspection,
                        inspection.ApplyBlockers,
                        intro: null,
                        "今は「日本語化する」はできません。",
                        recheck: true);

            case PatchStatus.Applied:
                return Installed(
                    inspection,
                    new StatusView(
                        $"状態：日本語化済み（v{inspection.Manifest?.Version}）",
                        StatusTone.Good,
                        PlayHint + "\n" + (inspection.InstalledByNewerVersion
                            ? $"このツール（v{toolVersion}）より新しいバージョンで日本語化されているため、再適用や修復は新しいバージョンのツールで行ってください。「元に戻す」で取り除くことはできます。"
                            : "「元に戻す」を押すと、このツールが追加したファイルだけを削除して元の状態に戻します。"),
                        DetailLines(inspection.Details),
                        MainAction.Restore,
                        true,
                        SecondaryAction.None),
                    intro: PlayHint);

            case PatchStatus.UpdateAvailable:
                return Installed(
                    inspection,
                    new StatusView(
                        "状態：日本語化済み（再適用をおすすめします）",
                        StatusTone.Warning,
                        "「再適用する」を押すと、今のゲームとこのツールの翻訳で日本語化し直します。\n「元に戻す」で取り除くこともできます。",
                        DetailLines(inspection.Details),
                        MainAction.Restore,
                        true,
                        SecondaryAction.Reapply),
                    intro: null,
                    blockedStatus: "状態：日本語化済み（今は再適用できません）");

            case PatchStatus.Damaged when inspection.Manifest is { } manifest:
                var status = manifest.InProgress
                    ? "状態：日本語化が途中で中断されています"
                    : "状態：日本語化済み（一部のファイルに問題があります）";
                return Installed(
                    inspection,
                    inspection.InstalledByNewerVersion
                        ? new StatusView(
                            status,
                            StatusTone.Error,
                            $"このツール（v{toolVersion}）より新しいバージョンで日本語化されています。新しいバージョンのツールで修復するか、「元に戻す」で取り除いてください。",
                            DetailLines(inspection.Details),
                            MainAction.Restore,
                            true,
                            SecondaryAction.None)
                        : new StatusView(
                            status,
                            StatusTone.Error,
                            "「修復する」で日本語化し直すか、「元に戻す」で取り除いてください。",
                            DetailLines(inspection.Details),
                            MainAction.Restore,
                            true,
                            SecondaryAction.Repair),
                    intro: null);

            case PatchStatus.Damaged when inspection.Leftovers.Count > 0:
                // Without a record, nothing tells that this tool added them: they are what it generates or identical to its own.
                return Installed(
                    inspection,
                    new StatusView(
                        "状態：前回の日本語化のファイルが残っています",
                        StatusTone.Error,
                        LeftoversIntro + "「元に戻す」を押すと、このツールが生成したファイルと、このツールのものと同じ内容のファイル（下の一覧）だけを削除します。" +
                        (inspection.OtherJapaneseLocales.Count > 0
                            ? "ゲームに別の日本語（公式の日本語、または別の日本語化の可能性があります）があるため、そのあとも、このツールでは日本語化しません。"
                            : "そのあと、もう一度日本語化できます（できないときは、理由を画面に表示します）。"),
                        DetailLines(inspection.Details, "「元に戻す」で削除するファイル:", inspection.Leftovers),
                        MainAction.Restore,
                        true,
                        SecondaryAction.None),
                    intro: LeftoversIntro);

            case PatchStatus.Damaged:
                return new StatusView(
                    "状態：確認できませんでした",
                    StatusTone.Error,
                    "ファイルを読み取れなかったため、状態を確認できませんでした。ゲームや他のアプリを閉じてから「再確認する」を押してください。解決しない場合は「ログを開く」でログを確認してください。",
                    DetailLines(inspection.Details),
                    MainAction.Recheck,
                    true,
                    SecondaryAction.None);

            case PatchStatus.Conflict when inspection is { Manifest: not null, ReplacedFiles.Count: > 0 }:
                // Another Japanese (maybe the official one) replaced files this tool added: repairing would replace it, so
                // only a restore is offered, which leaves it (also over the record of a newer version: Restore does not mind).
                return Installed(
                    inspection,
                    new StatusView(
                        "状態：日本語化したファイルが、別の日本語に置き換えられています",
                        StatusTone.Warning,
                        ReplacedIntro + "\n" +
                        (NamesLocaleConfig(inspection.ReplacedFiles)
                            ? "「元に戻す」を押すと、" + ReplacedFolderStays
                            : ReplacedTextOnlyNote + "「元に戻す」を押すと、置き換えられたファイルは残し、" + ReplacedFilesStay),
                        DetailLines(inspection.Details),
                        MainAction.Restore,
                        true,
                        SecondaryAction.None),
                    intro: ReplacedIntro);

            case PatchStatus.Conflict when inspection.InstalledByNewerVersion:
                return new StatusView(
                    "状態：新しいバージョンのツールで日本語化されています",
                    StatusTone.Error,
                    $"このツール（v{toolVersion}）では変更できません。新しいバージョンのツールを使ってください。",
                    DetailLines(inspection.Details),
                    MainAction.Restore,
                    false,
                    SecondaryAction.None);

            case PatchStatus.Conflict when inspection.OtherJapaneseLocales.Count > 0:
                // It may be the game's official Japanese: never suggest deleting it (nor anything else while it is there,
                // since this tool would not add a second Japanese anyway).
                return new StatusView(
                    "状態：ゲームに別の日本語があります",
                    StatusTone.Warning,
                    "公式の日本語、または別の日本語化がゲームにあるため、このツールでは日本語化しません。" +
                    "ゲームの Options（オプション）→ Language（言語）で、その日本語を選べます。",
                    DetailLines(inspection.Details),
                    MainAction.Recheck,
                    true,
                    SecondaryAction.None);

            default:
                // Files are mentioned in the details already when the details name them (a font is named by its file name only).
                var unmentioned = inspection.ForeignFiles
                    .Where(f => !inspection.Details.Any(d => d.Contains(f, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                return new StatusView(
                    "状態：日本語化の記録がない日本語ファイルがあります",
                    StatusTone.Error,
                    "公式の日本語、別の日本語化、または手動で導入したファイルの可能性があるため、このツールでは変更しません。" +
                    $"不要なら、下に表示したファイルを手で削除するか別の場所に移してから「再確認する」を押してください（場所：{FilesLocation} の中）。",
                    DetailLines(inspection.Details, "移動または削除が必要なもの:", unmentioned),
                    MainAction.Recheck,
                    true,
                    SecondaryAction.None);
        }
    }

    /// <summary>
    /// A state in which this tool's files can be removed (「元に戻す」) and maybe reapplied or repaired (the link), unless Core
    /// would refuse (<see cref="PatchInspection.RestoreBlockers"/>, <see cref="PatchInspection.ReapplyBlockers"/>): then only
    /// a re-check is offered, or the link is left out, and the guidance (after <paramref name="intro"/>) says why and what
    /// the user can do. <paramref name="blockedStatus"/> replaces a status line that recommends what cannot be done.
    /// </summary>
    private static StatusView Installed(PatchInspection inspection, StatusView view, string? intro, string? blockedStatus = null)
    {
        if (view is { Main: MainAction.Restore, MainEnabled: true } && inspection.RestoreBlockers.Count > 0)
        {
            return Blocked(
                view with { Status = blockedStatus ?? view.Status, Main = MainAction.Recheck, Secondary = SecondaryAction.None },
                inspection,
                inspection.RestoreBlockers,
                intro,
                "今は、このツールでファイルを変更できません。",
                recheck: true);
        }

        if (view.Secondary != SecondaryAction.None && inspection.ReapplyBlockers.Count > 0)
        {
            return Blocked(
                view with { Status = blockedStatus ?? view.Status, Secondary = SecondaryAction.None },
                inspection,
                inspection.ReapplyBlockers,
                intro,
                $"今は「{view.SecondaryText}」はできません。",
                recheck: false,
                tail: "「元に戻す」で取り除くことはできます。");
        }

        return view;
    }

    /// <summary>
    /// The view for an operation that Core would refuse: the guidance (after <paramref name="intro"/>) is
    /// <paramref name="lead"/>, one line per kind of reason (what is wrong and what the user can do) and
    /// <paramref name="tail"/>, and the details say which files. More than <see cref="MaxGuidanceReasons"/> reasons would
    /// push the details out of the window: they are then the first lines of the details instead, and the guidance says so.
    /// </summary>
    /// <param name="recheck">True when the main button is 「再確認する」.</param>
    private static StatusView Blocked(
        StatusView view,
        PatchInspection inspection,
        IReadOnlyList<Blocker> blockers,
        string? intro,
        string lead,
        bool recheck,
        string? tail = null)
    {
        var reasons = Reasons(blockers, recheck);
        var moved = reasons.Count > MaxGuidanceReasons;
        var guidance = new List<string> { lead };
        if (moved)
        {
            guidance.Add(SeeDetails);
        }
        else
        {
            guidance.AddRange(reasons);
        }

        if (tail is not null)
        {
            guidance.Add(tail);
        }

        return view with
        {
            Guidance = Lines(intro, string.Join("\n", guidance)),
            Details = BlockedDetails(inspection, blockers, moved ? reasons : null),
        };
    }

    /// <summary>One line per kind of reason: what is wrong and what the user can do about it.</summary>
    /// <param name="recheck">True when the main button is 「再確認する」.</param>
    private static List<string> Reasons(IReadOnlyList<Blocker> blockers, bool recheck)
    {
        var kinds = blockers.Select(b => b.Kind).ToHashSet();
        var lines = new List<string>();
        if (kinds.Contains(BlockerKind.OtherJapanese))
        {
            // Never advise removing it: it may be the game's official Japanese.
            lines.Add("ゲームに別の日本語（公式の日本語、または別の日本語化の可能性があります）があるため、このツールでは日本語化し直しません。");
        }

        if (kinds.Contains(BlockerKind.InTheWay))
        {
            lines.Add($"このツールの記録にないファイルや、日本語化の後に変更されたフォントがあります。不要なら、下に表示したファイルを移動するか削除してください（場所：{FilesLocation} の中）。");
        }

        if (kinds.Contains(BlockerKind.MissingEnglish))
        {
            // Missing, or without any entry that can be read: Core's line says which, and what to do (verify the game files).
            lines.AddRange(blockers.Where(b => b.Kind == BlockerKind.MissingEnglish).Select(b => b.Detail).Distinct(StringComparer.Ordinal));
        }

        if (kinds.Contains(BlockerKind.Unreadable))
        {
            lines.Add(recheck
                ? "読み取れないファイルがあります（下の詳細を参照）。ゲームや他のアプリを閉じてから「再確認する」を押してください。解決しない場合は「ログを開く」でログを確認してください。"
                : "読み取れないファイルがあります（下の詳細を参照）。ゲームや他のアプリを閉じてください。");
        }

        if (kinds.Contains(BlockerKind.Link))
        {
            lines.Add("ゲームのフォルダの中にジャンクションまたはシンボリックリンクがあるため（下の詳細を参照）、安全のため、このツールでは変更しません。");
        }

        return lines;
    }

    /// <summary>
    /// The details, the reasons that they do not mention yet (a reason about a file that a line names already is not
    /// added: one line per file), and the files to move or delete that no line names. <paramref name="reasons"/> (the lines
    /// of <see cref="Reasons"/> that the guidance does not show) come first.
    /// </summary>
    private static IReadOnlyList<string> BlockedDetails(PatchInspection inspection, IReadOnlyList<Blocker> blockers, IReadOnlyList<string>? reasons = null)
    {
        var added = blockers
            .Where(b => !inspection.Details.Contains(b.Detail)
                        && (b.File is null || !inspection.Details.Any(d => NamesPath(d, b.File))))
            .Select(b => b.Detail)
            .Distinct(StringComparer.Ordinal);
        var details = inspection.Details.Concat(added).ToList();
        var files = blockers
            .Where(b => b is { Kind: BlockerKind.InTheWay, File: not null })
            .Select(b => b.File!)
            .Where(f => !details.Any(d => d.Contains(f, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return DetailLines(details, "移動または削除が必要なもの:", files, reasons);
    }

    /// <summary>True when the line names the path itself (not only a file inside it, when it is a folder).</summary>
    private static bool NamesPath(string line, string path)
    {
        for (var i = line.IndexOf(path, StringComparison.OrdinalIgnoreCase); i >= 0; i = line.IndexOf(path, i + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = i + path.Length;
            if (end == line.Length || (line[end] != '/' && line[end] != '\\'))
            {
                return true;
            }
        }

        return false;
    }

    private static string Lines(string? intro, string text) => intro is null ? text : intro + "\n" + text;

    /// <summary>True when the files (relative to the game folder) include the config.json of the ja-JP folder.</summary>
    private static bool NamesLocaleConfig(IEnumerable<string> files) =>
        files.Any(f => f.Replace('\\', '/').EndsWith($"locales/{GameConstants.TargetLocale}/{GameConstants.LocaleConfigFileName}", StringComparison.OrdinalIgnoreCase));

    /// <summary>True for a recorded file in the game's fonts folder (paths relative to the game folder).</summary>
    private static bool IsFont(string? path) =>
        path is not null
        && path.Replace('\\', '/').StartsWith($"{GameConstants.DataDirectoryName}/StreamingAssets/fonts/", StringComparison.OrdinalIgnoreCase);

    /// <param name="details">Lines of the details (paths shortened).</param>
    /// <param name="listTitle">Title of the list of <paramref name="files"/>, after the details.</param>
    /// <param name="files">Files to list (paths shortened).</param>
    /// <param name="reasons">Lines to show first, as they are; a detail that says the same as one of them is not repeated.</param>
    private static IReadOnlyList<string> DetailLines(
        IEnumerable<string> details,
        string? listTitle = null,
        IReadOnlyList<string>? files = null,
        IReadOnlyList<string>? reasons = null)
    {
        var first = reasons?.Select(r => "・" + r).ToList() ?? [];
        var lines = first.Concat(details.Select(d => "・" + Shorten(d)).Where(d => !first.Contains(d))).ToList();
        if (listTitle is not null && files is { Count: > 0 })
        {
            lines.Add(listTitle);
            lines.AddRange(files.Select(f => "　" + Shorten(f)));
        }

        if (lines.Count > MaxDetailLines)
        {
            var shown = MaxDetailLines - 1;
            lines = lines.Take(shown).Append($"ほか {lines.Count - shown} 件").ToList();
        }

        return lines;
    }
}
