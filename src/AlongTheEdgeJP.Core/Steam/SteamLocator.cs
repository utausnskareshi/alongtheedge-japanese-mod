using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AlongTheEdgeJP.Core.Steam;

/// <summary>Where Steam is installed according to the system (abstracted for tests).</summary>
public interface ISteamRegistry
{
    /// <summary>Candidate Steam installation folders, most reliable first.</summary>
    IEnumerable<string> GetSteamInstallPaths();

    /// <summary>InstallLocation of the "Steam App {appId}" uninstall entry, if any.</summary>
    string? GetUninstallLocation(int appId);
}

[SupportedOSPlatform("windows")]
public sealed class WindowsSteamRegistry : ISteamRegistry
{
    public IEnumerable<string> GetSteamInstallPaths()
    {
        var paths = new List<string?>
        {
            Read(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
            Read(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            Read(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"),
        };

        return paths.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Replace('/', '\\'));
    }

    public string? GetUninstallLocation(int appId)
    {
        var key = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App {appId}";
        return Read(Registry.LocalMachine, key, "InstallLocation")
            ?? Read(Registry.LocalMachine, key.Replace("SOFTWARE\\", "SOFTWARE\\WOW6432Node\\"), "InstallLocation");
    }

    private static string? Read(RegistryKey hive, string subKey, string name)
    {
        try
        {
            using var key = hive.OpenSubKey(subKey);
            return key?.GetValue(name) as string;
        }
        catch (Exception)
        {
            return null;
        }
    }
}

/// <summary>Finds the Steam installation of Along the Edge.</summary>
public sealed class SteamLocator
{
    /// <summary>The folder name under steamapps/common when the appmanifest does not give a usable one.</summary>
    private const string DefaultInstallDir = "Along the Edge";

    private readonly ISteamRegistry registry;
    private readonly Action<string>? log;

    public SteamLocator(ISteamRegistry registry, Action<string>? log = null)
    {
        this.registry = registry;
        this.log = log;
    }

    public GameLocation? FindGame()
    {
        var libraries = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var steamRoot in registry.GetSteamInstallPaths())
        {
            if (!Directory.Exists(steamRoot))
            {
                log?.Invoke($"Steam folder not found: {steamRoot}");
                continue;
            }

            foreach (var library in GetLibraryFolders(steamRoot))
            {
                if (TryGetFullPath(library) is { } full && seen.Add(full))
                {
                    libraries.Add(library);
                }
            }
        }

        // The library whose appmanifest lists the game is where Steam installed it; a folder elsewhere may be a stale copy.
        foreach (var library in libraries.Where(HasAppManifest).Concat(libraries.Where(l => !HasAppManifest(l))))
        {
            var found = FindInLibrary(library);
            if (found is not null)
            {
                return found;
            }
        }

        var uninstall = registry.GetUninstallLocation(GameConstants.SteamAppId);
        if (GameLocation.LooksLikeGame(uninstall))
        {
            log?.Invoke($"Found through uninstall registry: {uninstall}");
            return new GameLocation(uninstall!, "uninstall registry");
        }

        return null;
    }

    /// <summary>The Steam folder itself plus every library listed in libraryfolders.vdf.</summary>
    public IReadOnlyList<string> GetLibraryFolders(string steamRoot)
    {
        var result = new List<string> { steamRoot };
        foreach (var vdf in new[]
                 {
                     Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf"),
                     Path.Combine(steamRoot, "config", "libraryfolders.vdf"),
                 })
        {
            if (!File.Exists(vdf))
            {
                continue;
            }

            try
            {
                var root = KeyValues.Parse(File.ReadAllText(vdf));
                var folders = root["libraryfolders"] ?? root["LibraryFolders"];
                if (folders is null)
                {
                    continue;
                }

                foreach (var child in folders.Children)
                {
                    // New format: "0" { "path" "D:\\SteamLibrary" ... }   Old format: "1" "D:\\SteamLibrary"
                    var path = child.Value ?? child.GetString("path");
                    if (!string.IsNullOrWhiteSpace(path) && char.IsDigit(child.Name.FirstOrDefault()))
                    {
                        result.Add(path.Replace('/', '\\'));
                    }
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"Could not read {vdf}: {ex.Message}");
            }
        }

        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string AppManifestPath(string library) =>
        Path.Combine(library, "steamapps", $"appmanifest_{GameConstants.SteamAppId}.acf");

    private static bool HasAppManifest(string library) => File.Exists(AppManifestPath(library));

    private static string? TryGetFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>A folder name Steam could have created (not empty, no path separators or invalid characters, not "." or "..").</summary>
    private static bool IsValidInstallDir(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && name.Trim() is not ("." or "..");

    private GameLocation? FindInLibrary(string library)
    {
        var steamapps = Path.Combine(library, "steamapps");
        var manifestPath = AppManifestPath(library);
        string? buildId = null;
        var installDir = DefaultInstallDir;

        if (File.Exists(manifestPath))
        {
            try
            {
                var state = KeyValues.Parse(File.ReadAllText(manifestPath))["AppState"];
                var listed = state?.GetString("installdir");
                if (IsValidInstallDir(listed))
                {
                    installDir = listed!;
                }
                else
                {
                    log?.Invoke($"Unusable installdir in {manifestPath}: \"{listed}\"; trying \"{DefaultInstallDir}\"");
                }

                buildId = state?.GetString("buildid");
            }
            catch (Exception ex)
            {
                log?.Invoke($"Could not read {manifestPath}: {ex.Message}");
            }
        }

        var root = Path.Combine(steamapps, "common", installDir);
        if (GameLocation.LooksLikeGame(root))
        {
            log?.Invoke($"Found game in library {library} (manifest: {File.Exists(manifestPath)})");
            return new GameLocation(root, $"Steam library {library}", buildId);
        }

        return null;
    }
}
