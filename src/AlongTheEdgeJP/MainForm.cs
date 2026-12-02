using System.ComponentModel;
using System.Diagnostics;
using System.Media;
using System.Windows.Forms.Automation;
using AlongTheEdgeJP.Core;
using AlongTheEdgeJP.Core.Patching;

namespace AlongTheEdgeJP;

/// <summary>
/// One window, one main button: 「日本語化する」 when the game is untouched, 「元に戻す」 once patched.
/// The state is checked in the background (<see cref="StatusView"/> decides what is shown): at start, after every
/// operation, when the window comes to the front again (at most every few seconds) and, while the game runs, until it
/// has closed. While files are being changed, the window cannot be closed.
/// </summary>
internal sealed class MainForm : Form
{
    // Text colors with a contrast of 4.5:1 or more on the window's background (#F0F0F0), as WCAG AA asks of normal text:
    // 4.99:1, 5.11:1 and 4.93:1. With high contrast on, the system's text color is used instead (ToneColor).
    private static readonly Color Green = Color.FromArgb(0x2B, 0x75, 0x30);
    private static readonly Color Amber = Color.FromArgb(0x93, 0x57, 0x00);
    private static readonly Color Red = Color.FromArgb(0xC6, 0x28, 0x28);

    /// <summary>When the window comes to the front again, the state is checked again at most this often.</summary>
    private static readonly TimeSpan RecheckInterval = TimeSpan.FromSeconds(3);

    /// <summary>Win32 ERROR_CANCELLED: the user declined the UAC prompt.</summary>
    private const int ErrorCancelled = 1223;

    private readonly GameLocation game;
    private readonly Patcher patcher;

    // The names are the UI Automation ids. The status and the guidance are live regions: screen readers announce a change
    // (the check finished, the game was closed, an operation ended) without moving the focus.
    private readonly Label statusLabel = new()
    {
        Name = "statusLabel",
        AutoSize = true,
        Anchor = AnchorStyles.Left | AnchorStyles.Right,
        Font = new Font("Yu Gothic UI", 12f, FontStyle.Bold),
        Margin = new Padding(0, 12, 0, 4),
        LiveSetting = AutomationLiveSetting.Polite,
    };

    private readonly Label guidanceLabel = new()
    {
        Name = "guidanceLabel",
        AutoSize = true,
        Anchor = AnchorStyles.Left | AnchorStyles.Right,
        Margin = new Padding(2, 0, 0, 8),
        LiveSetting = AutomationLiveSetting.Polite,
    };

    private readonly TextBox detailsBox = new()
    {
        Name = "detailsBox",
        Multiline = true,
        ReadOnly = true,
        WordWrap = true,
        ScrollBars = ScrollBars.Vertical,
        BorderStyle = BorderStyle.FixedSingle,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 0, 0, 6),
        AccessibleName = "詳細",
    };

    private readonly Button actionButton = new()
    {
        Name = "actionButton",
        Dock = DockStyle.Fill,
        Font = new Font("Yu Gothic UI", 12f, FontStyle.Bold),
        Margin = new Padding(40, 4, 40, 4),
    };

    private readonly LinkLabel secondaryLink = new()
    {
        Name = "secondaryLink",
        AutoSize = true,
        Anchor = AnchorStyles.None,
        Margin = new Padding(0, 6, 0, 6),
    };

    private readonly System.Windows.Forms.Timer gameTimer = new() { Interval = 2000 };

    private StatusView view = StatusView.Checking;
    private PatchInspection? inspection;
    private bool gameRunning;
    private Task? pendingCheck;
    private DateTime lastChecked = DateTime.MinValue;
    private string? lastLoggedState;
    private bool timerTicking;

    /// <summary>A button was clicked and its flow (confirmation, operation, result) has not finished.</summary>
    private bool acting;

    /// <summary>Files are being changed: the buttons are disabled and the window cannot be closed.</summary>
    private bool busy;

    public MainForm(GameLocation game, PatchPayload payload)
    {
        this.game = game;
        patcher = new Patcher(game, payload, log: AppLog.Write);

        SuspendLayout();
        Name = "MainForm";
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(580, 470);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Text = $"{AppInfo.Title} v{AppInfo.Version}";
        if (LoadIcon() is { } icon)
        {
            Icon = icon;
        }

        var pathBox = new TextBox
        {
            Name = "pathBox",
            Text = game.RootDirectory,
            ReadOnly = true,
            BorderStyle = BorderStyle.FixedSingle,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0),
            AccessibleName = "インストール先",
        };
        pathBox.Select(0, 0);

        var layout = new TableLayoutPanel
        {
            Name = "layout",
            Dock = DockStyle.Fill,
            Padding = new Padding(20, 16, 20, 12),
            ColumnCount = 1,
        };
        layout.SuspendLayout();
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        AddRow(layout, new RowStyle(SizeType.AutoSize), new Label
        {
            Name = "titleLabel",
            Text = AppInfo.Title,
            AutoSize = true,
            Font = new Font("Yu Gothic UI", 16f, FontStyle.Bold),
        });
        AddRow(layout, new RowStyle(SizeType.AutoSize), new Label
        {
            Name = "subtitleLabel",
            Text = $"非公式・有志翻訳　v{AppInfo.Version}　（Nova-box とは関係ありません）",
            AutoSize = true,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(2, 0, 0, 10),
        });
        AddRow(layout, new RowStyle(SizeType.AutoSize), new Label
        {
            Name = "pathLabel",
            Text = "インストール先",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(2, 0, 0, 2),
        });
        AddRow(layout, new RowStyle(SizeType.AutoSize), pathBox);
        AddRow(layout, new RowStyle(SizeType.AutoSize), statusLabel);
        AddRow(layout, new RowStyle(SizeType.AutoSize), guidanceLabel);
        AddRow(layout, new RowStyle(SizeType.Percent, 100f), detailsBox);
        AddRow(layout, new RowStyle(SizeType.Absolute, 58f), actionButton);
        AddRow(layout, new RowStyle(SizeType.Absolute, 30f), secondaryLink);
        AddRow(layout, new RowStyle(SizeType.AutoSize), BuildFooter());
        Controls.Add(layout);
        layout.ResumeLayout(false);
        layout.PerformLayout();
        ResumeLayout(false);
        PerformLayout();

        actionButton.Click += (_, _) => Fire(OnMainClickedAsync);
        secondaryLink.LinkClicked += (_, _) => Fire(OnSecondaryClickedAsync);
        gameTimer.Tick += (_, _) => Fire(OnGameTimerAsync);
        Render(StatusView.Checking);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        AppLog.Write($"Window: {DeviceDpi} dpi, client {ClientSize.Width}x{ClientSize.Height}, high contrast: {SystemInformation.HighContrast}");
        Fire(async () =>
        {
            await CheckNowAsync();
            FocusMain();
        });
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);

        // Files may have changed while the window was in the background (Explorer, Steam, the game).
        if (inspection is not null && !acting && !busy && pendingCheck is not { IsCompleted: false }
            && DateTime.UtcNow - lastChecked >= RecheckInterval)
        {
            Fire(CheckNowAsync);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (busy)
        {
            // Ending the process now could leave a half-changed game folder.
            e.Cancel = true;
            AppLog.Write($"Close requested while files are being changed ({e.CloseReason}); the window stays open");
            SetLiveText(guidanceLabel, "処理が終わるまで、このウィンドウは閉じられません。完了までお待ちください。");
            guidanceLabel.ForeColor = ToneColor(StatusTone.Warning);
            SystemSounds.Beep.Play();
        }

        base.OnFormClosing(e);
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            Close();
            return true;
        }

        return base.ProcessDialogKey(keyData);
    }

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        Render(view); // high contrast was switched on or off
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            gameTimer.Dispose();
        }

        base.Dispose(disposing);
    }

    private static void AddRow(TableLayoutPanel layout, RowStyle style, Control control)
    {
        layout.RowStyles.Add(style);
        layout.RowCount = layout.RowStyles.Count;
        layout.Controls.Add(control, 0, layout.RowCount - 1);
    }

    private static Icon? LoadIcon()
    {
        // All sizes of app.ico (Icon.ExtractAssociatedIcon gives only 32x32, which is blurred at high DPI).
        try
        {
            using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("AlongTheEdgeJP.app.ico");
            return stream is null ? null : new Icon(stream);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or Win32Exception)
        {
            AppLog.Write($"Could not load the icon: {ex.Message}");
            return null;
        }
    }

    private static Color ToneColor(StatusTone tone) =>
        SystemInformation.HighContrast
            ? SystemColors.ControlText
            : tone switch
            {
                StatusTone.Good => Green,
                StatusTone.Warning => Amber,
                StatusTone.Error => Red,
                _ => SystemColors.ControlText,
            };

    private FlowLayoutPanel BuildFooter()
    {
        var footer = new FlowLayoutPanel
        {
            Name = "footer",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            WrapContents = true,
            Margin = new Padding(0, 6, 0, 0),
        };
        AddLink(footer, "readmeLink", "説明書（README）を開く", OpenReadme);
        AddLink(footer, "gameFolderLink", "ゲームのフォルダを開く", () => OpenShell(game.RootDirectory));
        AddLink(footer, "logLink", "ログを開く", OpenLogFolder);
        if (AppInfo.RepositoryUrl is { } repo)
        {
            AddLink(footer, "repositoryLink", "配布ページ", () => OpenUrl(repo));
        }

        return footer;
    }

    private static void AddLink(Control parent, string name, string text, Action onClick)
    {
        var link = new LinkLabel { Name = name, Text = text, AutoSize = true, Margin = new Padding(0, 0, 16, 2) };
        link.LinkClicked += (_, _) => onClick();
        parent.Controls.Add(link);
    }

    // ---- State ----

    private StatusView Current() =>
        inspection is null ? StatusView.Checking : StatusView.From(inspection, gameRunning, AppInfo.Version);

    /// <summary>Checks the state now (after any check in progress) and shows it, unless files are being changed.</summary>
    private async Task CheckNowAsync()
    {
        while (pendingCheck is { IsCompleted: false } running)
        {
            await running;
        }

        pendingCheck = CheckAsync();
        await pendingCheck;
    }

    private async Task CheckAsync()
    {
        var (result, running) = await Task.Run(TakeSnapshot);
        lastChecked = DateTime.UtcNow;
        inspection = result;
        gameRunning = running;
        gameTimer.Enabled = running;
        var state = $"State: {result.Status}{(running ? " (game running)" : string.Empty)} {string.Join(" / ", result.Details)}";
        if (state != lastLoggedState)
        {
            AppLog.Write(state);
            lastLoggedState = state;
        }

        if (!busy)
        {
            Render(Current());
        }
    }

    /// <summary>Runs on a worker thread: reads the game folder (never changes it).</summary>
    private (PatchInspection Inspection, bool GameRunning) TakeSnapshot()
    {
        PatchInspection result;
        try
        {
            result = patcher.Inspect();
        }
        catch (Exception ex)
        {
            AppLog.Write($"Inspect failed: {ex}");
            result = new PatchInspection(PatchStatus.Damaged, null, new[] { "状態を確認できませんでした: " + ex.Message }, false, false);
        }

        return (result, patcher.IsGameRunning());
    }

    /// <summary>While the game runs, watches for it to close (cheap: only the process list is read).</summary>
    private async Task OnGameTimerAsync()
    {
        if (timerTicking || acting || busy || pendingCheck is { IsCompleted: false })
        {
            return;
        }

        timerTicking = true;
        try
        {
            var running = await Task.Run(patcher.IsGameRunning);
            if (running != gameRunning && !acting && !busy)
            {
                await CheckNowAsync();
            }
        }
        finally
        {
            timerTicking = false;
        }
    }

    private void Render(StatusView next)
    {
        var couldPress = view is { Main: not MainAction.None, MainEnabled: true };
        view = next;
        SetLiveText(statusLabel, next.Status);
        statusLabel.ForeColor = ToneColor(next.Tone);
        SetLiveText(guidanceLabel, next.Guidance);
        guidanceLabel.ForeColor = ToneColor(next.GuidanceTone);
        var details = string.Join(Environment.NewLine, next.Details);
        if (detailsBox.Text != details)
        {
            detailsBox.Text = details;
            detailsBox.Select(0, 0);
        }

        detailsBox.Visible = next.Details.Count > 0;
        actionButton.Text = next.MainText;
        actionButton.Visible = next.Main != MainAction.None;
        actionButton.Enabled = next.MainEnabled;
        secondaryLink.Text = next.SecondaryText;
        secondaryLink.Visible = next.Secondary != SecondaryAction.None;

        // The main button can be pressed now and could not before (e.g. the game was closed): the focus goes to it from where
        // nothing can be done (the read-only path box gets it when the window opens while the game runs), but never from a
        // button or link the user chose, nor while a click is handled (its flow sets the focus when it ends).
        if (!couldPress && next is { Main: not MainAction.None, MainEnabled: true } && !acting && !busy && FocusIsIdle())
        {
            FocusMain();
        }
    }

    /// <summary>True when the focus is where nothing can be done: in a read-only box (the path, the details) or nowhere.</summary>
    private bool FocusIsIdle() => ActiveControl is null or TextBox { ReadOnly: true };

    /// <summary>Changes the text of a live region (the status, the guidance) and lets screen readers announce it.</summary>
    private static void SetLiveText(Label label, string text)
    {
        if (label.Text == text)
        {
            return;
        }

        // A Label whose LiveSetting is not Off announces its own text change (Label.OnTextChanged raises LiveRegionChanged),
        // but only when its accessibility object exists: create it first, and do not raise the event a second time, which a
        // screen reader could read twice (local test R-01). Before the handle exists, nothing can listen.
        if (label.IsHandleCreated)
        {
            _ = label.AccessibilityObject;
        }

        label.Text = text;
    }

    private void FocusMain()
    {
        if (IsDisposed)
        {
            return;
        }

        if (actionButton.Visible && actionButton.Enabled)
        {
            actionButton.Focus();
        }
        else if (secondaryLink.Visible)
        {
            secondaryLink.Focus();
        }
    }

    // ---- Actions ----

    private async Task OnMainClickedAsync()
    {
        if (acting || busy)
        {
            return;
        }

        acting = true;
        try
        {
            var clicked = view.Main;
            await WaitForCheckAsync();
            if (IsDisposed || view.Main != clicked || !view.MainEnabled)
            {
                return; // closed, or the state changed meanwhile (the window shows the new one)
            }

            switch (clicked)
            {
                case MainAction.Apply:
                    await ApplyAsync();
                    break;
                case MainAction.Restore:
                    await RestoreAsync();
                    break;
                case MainAction.Recheck:
                    await RecheckAsync();
                    break;
            }
        }
        finally
        {
            acting = false;
        }
    }

    private async Task OnSecondaryClickedAsync()
    {
        if (acting || busy)
        {
            return;
        }

        acting = true;
        try
        {
            var clicked = view.Secondary;
            await WaitForCheckAsync();
            if (IsDisposed || view.Secondary != clicked || clicked == SecondaryAction.None)
            {
                return;
            }

            await ReapplyAsync(repair: clicked == SecondaryAction.Repair);
        }
        finally
        {
            acting = false;
        }
    }

    /// <summary>Lets a check in progress finish, so that a click acts on the state the window shows.</summary>
    private async Task WaitForCheckAsync()
    {
        if (pendingCheck is { IsCompleted: false } running)
        {
            UseWaitCursor = true;
            try
            {
                await running;
            }
            finally
            {
                UseWaitCursor = busy;
            }
        }
    }

    private async Task ApplyAsync()
    {
        var result = await RunAsync("日本語化しています…", patcher.Apply, "日本語化する");
        if (result is not null)
        {
            ShowMessage(StatusView.ApplyDoneMessage(result, again: false), MessageBoxIcon.Information);
            FocusMain();
        }
    }

    private async Task RestoreAsync()
    {
        if (!Confirm(StatusView.RestoreQuestion(inspection), MessageBoxIcon.Question, defaultNo: true))
        {
            return;
        }

        var result = await RunAsync("元に戻しています…", () => patcher.Restore(removeModifiedFiles: false), "元に戻す");
        if (result is null)
        {
            return;
        }

        if (result.KeptModified.Count > 0)
        {
            // Restore removed nothing: the changed files may hold the user's own edits.
            var removeAll = Confirm(
                "次のファイルは日本語化の後に変更されています（まだ何も削除していません）。\n\n" + StatusView.FileList(result.KeptModified) +
                "\n\nこれらも削除して、元に戻しますか？\n「いいえ」を選ぶと、何も変更しません。",
                MessageBoxIcon.Warning,
                defaultNo: true);
            if (!removeAll)
            {
                AppLog.Write("Restore declined: changed files found, nothing was removed");
                FocusMain();
                return;
            }

            result = await RunAsync("元に戻しています…", () => patcher.Restore(removeModifiedFiles: true), "元に戻す");
            if (result is null)
            {
                return;
            }
        }

        ShowMessage(StatusView.RestoreDoneMessage(result, inspection), MessageBoxIcon.Information);
        FocusMain();
    }

    private async Task ReapplyAsync(bool repair)
    {
        if (repair && !Confirm(
                "日本語化し直しますか？\n\n変更されたファイルは、このツールの内容で置き換えられます。",
                MessageBoxIcon.Question,
                defaultNo: false))
        {
            return;
        }

        var result = await RunAsync(
            "日本語化し直しています…",
            () => patcher.Reapply(removeModifiedFiles: repair),
            repair ? "修復する" : "再適用する");
        if (result is not null)
        {
            ShowMessage(StatusView.ApplyDoneMessage(result, again: true), MessageBoxIcon.Information);
            FocusMain();
        }
    }

    private async Task RecheckAsync()
    {
        AppLog.Write("Re-check requested");
        Render(view.ForChecking());
        await Task.WhenAll(CheckNowAsync(), Task.Delay(400)); // long enough to see that it checked
        FocusMain();
    }

    /// <summary>
    /// Runs an operation on a worker thread, then checks the state once and shows it before any dialog. Errors are
    /// reported here (Core messages state what was changed); returns null after an error.
    /// </summary>
    private async Task<T?> RunAsync<T>(string busyText, Func<T> work, string actionName)
        where T : class
    {
        busy = true;
        UseWaitCursor = true;
        gameTimer.Stop();
        Render(view.ForBusy(busyText));
        AppLog.Write($"Start: {actionName}");
        T? result = null;
        Exception? error = null;
        try
        {
            result = await Task.Run(work);
            AppLog.Write($"Finished: {actionName}");
        }
        catch (Exception ex)
        {
            error = ex;
        }

        try
        {
            await CheckNowAsync();
        }
        finally
        {
            busy = false;
            UseWaitCursor = false;
            Render(Current());
        }

        if (error is null)
        {
            return result;
        }

        ReportError(error, actionName);
        FocusMain();
        return null;
    }

    private void ReportError(Exception error, string actionName)
    {
        switch (error)
        {
            case PatchException { AccessDenied: true } denied when !AppInfo.IsAdministrator:
                AppLog.Write($"Access denied: {denied}");
                if (Confirm(StatusView.AccessDeniedMessage(denied.Message, isAdministrator: false, actionName), MessageBoxIcon.Warning, defaultNo: false))
                {
                    RestartAsAdministrator();
                }

                break;

            case PatchException { AccessDenied: true } denied:
                AppLog.Write($"Access denied although running as administrator: {denied}");
                ShowMessage(StatusView.AccessDeniedMessage(denied.Message, isAdministrator: true, actionName), MessageBoxIcon.Error);
                break;

            case PatchException failure:
                AppLog.Write($"Failed: {failure}");
                ShowMessage(failure.Message, MessageBoxIcon.Error);
                break;

            default:
                AppLog.Write($"Unexpected: {error}");
                ShowMessage(
                    "予期しないエラーが発生しました。\n\n" + error.Message + "\n\n今の状態は画面に表示しています。詳細はログに記録されています:\n" + AppLog.DisplayPath,
                    MessageBoxIcon.Error);
                break;
        }
    }

    private void RestartAsAdministrator()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath ?? Application.ExecutablePath)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = RestartArguments.Build(Environment.GetCommandLineArgs().Skip(1).ToList()),
            });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            AppLog.Write("Restart as administrator: the UAC prompt was declined");
            return;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            AppLog.Write($"Could not restart as administrator: {ex}");
            ShowMessage("管理者として起動し直せませんでした。\n\n" + ex.Message, MessageBoxIcon.Error);
            return;
        }

        AppLog.Write("Restarting as administrator");

        // Closed once the current click has been handled completely (the form must not be used after Close).
        BeginInvoke(new MethodInvoker(Close));
    }

    /// <summary>Runs an async event handler; an unexpected exception is logged and shown instead of ending the process.</summary>
    private async void Fire(Func<Task> handler)
    {
        try
        {
            await handler();
        }
        catch (Exception ex)
        {
            AppLog.Write($"Unexpected: {ex}");
            ShowMessage("予期しないエラーが発生しました。\n\n" + ex.Message + "\n\n詳細はログに記録されています:\n" + AppLog.DisplayPath, MessageBoxIcon.Error);
        }
    }

    // ---- Dialogs and links ----

    private bool Confirm(string text, MessageBoxIcon icon, bool defaultNo) =>
        !IsDisposed
        && MessageBox.Show(
            this,
            text,
            AppInfo.Title,
            MessageBoxButtons.YesNo,
            icon,
            defaultNo ? MessageBoxDefaultButton.Button2 : MessageBoxDefaultButton.Button1) == DialogResult.Yes
        && !IsDisposed;

    private void ShowMessage(string text, MessageBoxIcon icon)
    {
        if (!IsDisposed)
        {
            MessageBox.Show(this, text, AppInfo.Title, MessageBoxButtons.OK, icon);
        }
    }

    private void OpenReadme()
    {
        var readme = Path.Combine(AppInfo.ExeDirectory, "README.txt");
        if (File.Exists(readme))
        {
            OpenShell(readme);
        }
        else if (AppInfo.RepositoryUrl is { } url)
        {
            OpenUrl(url);
        }
        else
        {
            ShowMessage("README.txt が見つかりません。配布 Zip を展開したフォルダから起動してください。", MessageBoxIcon.Information);
        }
    }

    private void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(AppLog.Directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowMessage("ログのフォルダを作れませんでした: " + ex.Message, MessageBoxIcon.Warning);
            return;
        }

        OpenShell(AppLog.Directory);
    }

    private void OpenUrl(string url)
    {
        if (AppInfo.IsAdministrator)
        {
            // A browser started from here would run as administrator too.
            ShowMessage(
                "管理者として実行中のため、ブラウザーは開きません。次のアドレスを、いつものブラウザーで開いてください（Ctrl+C でこのメッセージをコピーできます）。\n\n" + url,
                MessageBoxIcon.Information);
            return;
        }

        OpenShell(url);
    }

    private void OpenShell(string target)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowMessage("開けませんでした: " + ex.Message, MessageBoxIcon.Warning);
        }
    }
}
