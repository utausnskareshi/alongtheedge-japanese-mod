using AlongTheEdgeJP.Core;
using AlongTheEdgeJP.Core.Patching;
using AlongTheEdgeJP.Core.Steam;

namespace AlongTheEdgeJP;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        AppLog.Write($"=== {AppInfo.Title} v{AppInfo.Version} start ===");
        AppLog.Write(AppInfo.DescribeEnvironment(args));
        Application.ThreadException += (_, e) => ReportCrash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportCrash(e.ExceptionObject as Exception);

        using var instance = SingleInstance.TryAcquire(waitForPrevious: args.Contains(RestartArguments.Restarted));
        if (instance is null)
        {
            AppLog.Write("Another instance is already running");
            if (!SingleInstance.ActivateOther())
            {
                MessageBox.Show(
                    "このツールは既に起動しています。開いているウィンドウを使ってください。",
                    AppInfo.Title,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }

            return;
        }

        var game = FindGame(args);
        if (game is null)
        {
            AppLog.Write("Along the Edge was not found.");
            MessageBox.Show(
                "Along the Edge（Steam 版）が見つかりませんでした。\n\n" +
                "次の点を確かめてから、もう一度このツールを起動してください。\n" +
                "・Steam でゲームがインストールされているか\n" +
                "・ゲームを入れたドライブ（外付けのドライブなど）がつながっているか\n" +
                "・Steam のライブラリーでゲームを右クリック →「プロパティ」→「インストール済みファイル」→「ゲームファイルの整合性を確認」\n\n" +
                "それでも見つからない場合は、Zip の manual-install フォルダを使って手動で導入できます（README.txt を参照）。\n\n" +
                "調べた場所はログに記録しています:\n" + AppLog.DisplayPath,
                AppInfo.Title,
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        AppLog.Write($"Game: {game.RootDirectory} ({game.DetectedBy}, build {game.BuildId ?? "?"})");

        PatchPayload payload;
        try
        {
            payload = PatchPayload.LoadEmbedded();
        }
        catch (Exception ex)
        {
            ReportCrash(ex);
            return;
        }

        Application.Run(new MainForm(game, payload));
    }

    private static GameLocation? FindGame(string[] args)
    {
#if DEBUG
        // Debug builds only: test a copy of the game (never available in the released exe). A restart as administrator
        // passes it on (RestartArguments).
        if (RestartArguments.GameFolder(args) is { } dir)
        {
            AppLog.Write($"--game {dir} (debug build)");
            return GameLocation.LooksLikeGame(dir) ? new GameLocation(dir, "--game (debug build)") : null;
        }
#endif

        var registry = new WindowsSteamRegistry();
        var locator = new SteamLocator(registry, AppLog.Write);
        try
        {
            if (locator.FindGame() is { } game)
            {
                return game;
            }

            // Record where the game was looked for, so that a report shows why it was not found.
            var roots = registry.GetSteamInstallPaths().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            AppLog.Write(roots.Count == 0 ? "Steam is not registered (no SteamPath / InstallPath)" : "Steam folders: " + string.Join(" | ", roots));
            foreach (var root in roots.Where(Directory.Exists))
            {
                AppLog.Write($"Libraries of {root}: {string.Join(" | ", locator.GetLibraryFolders(root))}");
            }

            AppLog.Write($"Uninstall entry of app {GameConstants.SteamAppId}: {registry.GetUninstallLocation(GameConstants.SteamAppId) ?? "(none)"}");
        }
        catch (Exception ex)
        {
            AppLog.Write($"Game detection failed: {ex}");
        }

        return null;
    }

    private static void ReportCrash(Exception? ex)
    {
        AppLog.Write($"Unexpected error: {ex}");
        MessageBox.Show(
            "予期しないエラーが発生しました。\n\n" + (ex?.Message ?? "(不明)") + "\n\n詳細はログに記録されています:\n" + AppLog.DisplayPath,
            AppInfo.Title,
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
    }
}
