namespace AlongTheEdgeJP.Core;

/// <summary>Facts about the Steam release of Along the Edge that the patcher relies on.</summary>
public static class GameConstants
{
    public const int SteamAppId = 504390;
    public const string GameTitle = "Along the Edge";

    public const string ExeFileName = "Along-the-Edge.exe";
    public const string ProcessName = "Along-the-Edge";
    public const string DataDirectoryName = "Along-the-Edge_Data";

    /// <summary>Folder name of the locale we add. The game lists every folder under StreamingAssets/locales.</summary>
    public const string TargetLocale = "ja-JP";

    /// <summary>Locale used to fill keys that are missing from the translation (read from the user's own install).</summary>
    public const string SourceLocale = "en-US";

    public const string StringsFileName = "localizable.strings";
    public const string LocaleConfigFileName = "config.json";

    /// <summary>Written by the patcher next to the files it added; lists exactly what to remove on restore.</summary>
    public const string ManifestFileName = "AlongTheEdgeJP.patch.json";
}
