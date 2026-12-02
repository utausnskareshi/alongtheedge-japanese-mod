namespace AlongTheEdgeJP.Core.Patching;

/// <summary>A failed file operation, with a message the user can act on (Japanese).</summary>
internal sealed class FileOperationException : IOException
{
    public FileOperationException(string message, string summary, bool accessDenied, Exception? inner = null)
        : base(message, inner)
    {
        Summary = summary;
        AccessDenied = accessDenied;
    }

    /// <summary>The problem in a few words, without the path or advice (for status details).</summary>
    public string Summary { get; }

    /// <summary>The file or folder the failed operation was about (full path), when it is known.</summary>
    public string? Path { get; init; }

    /// <summary>
    /// True only for a real permission problem (not a read-only file, a file in use or a folder in the way). The message
    /// gives no advice about running as administrator: the UI adds it when that can help.
    /// </summary>
    public bool AccessDenied { get; }
}

/// <summary>
/// The patcher's file operations inside the game folder. Every failure becomes a <see cref="FileOperationException"/>
/// that says what went wrong in terms the user can act on.
/// </summary>
internal sealed class GameFiles
{
    /// <summary>Suffix of every temporary file of this tool. An interrupted run may leave them; they are always ours.</summary>
    public const string TempSuffix = ".atejp-tmp";

    /// <summary>Suffix of an installed file that was moved aside until an operation finishes (see <see cref="MovedAside"/>).</summary>
    public const string AsideSuffix = ".old" + TempSuffix;

    // Win32 error codes (the low word of the exception's HResult).
    private const int ErrorAccessDenied = 5;
    private const int ErrorWriteProtect = 19;
    private const int ErrorSharingViolation = 32;
    private const int ErrorLockViolation = 33;
    private const int ErrorHandleDiskFull = 39;
    private const int ErrorDiskFull = 112;
    private const int ErrorUserMappedFile = 1224;
    private const int ErrorDiskQuotaExceeded = 1295;

    private readonly GameLocation game;
    private readonly Action<string> log;

    public GameFiles(GameLocation game, Action<string> log)
    {
        this.game = game;
        this.log = log;
    }

    public static bool IsFileError(Exception ex) => ex is IOException or UnauthorizedAccessException;

    public static bool IsTemp(string path) => path.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase);

    public void Log(string message) => log(message);

    /// <summary>
    /// Turns an I/O exception into a message the user can act on, judged by its HResult and the state of the paths:
    /// in use, disk full, write-protected drive, a folder in the way, a read-only file, or (only then) no permission.
    /// </summary>
    /// <param name="path">The file or folder the operation was about (named in the message).</param>
    /// <param name="target">
    /// Only for creating a file or moving one: the file that was to be created. A folder with that name is in the way;
    /// for any other operation an existing folder says nothing (e.g. a folder that cannot be listed).
    /// </param>
    public FileOperationException Fail(Exception ex, string? path, string? target = null)
    {
        if (ex is FileOperationException known)
        {
            return known;
        }

        var at = path is null ? string.Empty : ": " + game.ToRelative(path);
        switch (Win32Error(ex))
        {
            case ErrorSharingViolation or ErrorLockViolation or ErrorUserMappedFile:
                return new($"ファイルが使用中です{at}\nゲームや他のアプリを閉じてから、もう一度お試しください。", "使用中です", false, ex) { Path = path };
            case ErrorDiskFull or ErrorHandleDiskFull or ErrorDiskQuotaExceeded:
                return new("ディスクの空き容量が足りません。空き容量を増やしてから、もう一度お試しください。", "ディスクの空き容量が足りません", false, ex) { Path = path };
            case ErrorWriteProtect:
                return new("ドライブが書き込み禁止になっているため、変更できません。", "書き込み禁止のドライブです", false, ex) { Path = path };
        }

        if (target is not null && Directory.Exists(target) && ex is not DirectoryNotFoundException)
        {
            return new($"同じ名前のフォルダがあるため、ファイルを作れません: {game.ToRelative(target)}", "同じ名前のフォルダがあります", false, ex) { Path = target };
        }

        if (path is not null && IsReadOnly(path))
        {
            return new($"読み取り専用のファイルがあるため、変更できません{at}", "読み取り専用です", false, ex) { Path = path };
        }

        if (ex is UnauthorizedAccessException || Win32Error(ex) == ErrorAccessDenied)
        {
            return new($"ゲームのフォルダのファイルにアクセスする権限がありません{at}", "アクセスする権限がありません", true, ex) { Path = path };
        }

        return new(ex.Message, ex.Message, false, ex) { Path = path };
    }

    public string Hash(string path)
    {
        try
        {
            return FileHash.Sha256File(path);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            throw Fail(ex, path);
        }
    }

    public byte[] ReadAllBytes(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            throw Fail(ex, path);
        }
    }

    /// <summary>True when the path is a junction or a symbolic link (false when it does not exist).</summary>
    public bool IsLink(string path)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            throw Fail(ex, path);
        }

        if ((attributes & FileAttributes.ReparsePoint) == 0)
        {
            return false;
        }

        try
        {
            // Other reparse points (e.g. cloud placeholders) are ordinary files and folders for us.
            FileSystemInfo info = (attributes & FileAttributes.Directory) != 0 ? new DirectoryInfo(path) : new FileInfo(path);
            return info.LinkTarget is not null;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            return true; // cannot tell: treat it as a link and leave it alone
        }
    }

    public void CreateDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            throw Fail(ex, path);
        }
    }

    /// <summary>
    /// Removes a folder this tool created if it is empty, clearing its read-only attribute first. Returns false (and logs
    /// why) when an empty folder could not be removed; a folder with something in it is left alone (true).
    /// </summary>
    public bool TryRemoveEmptyDirectory(string path)
    {
        try
        {
            if (!Directory.Exists(path) || IsLink(path) || Directory.EnumerateFileSystemEntries(path).Any())
            {
                return true;
            }

            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }

            Directory.Delete(path);
            log($"Removed folder {path}");
            return true;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            log($"Could not remove folder {path}: {ex.GetType().Name}: {ex.Message}");
            return !Directory.Exists(path);
        }
    }

    /// <summary>
    /// Creates a file that must not exist yet. The content goes to a temporary file first, so a file with the final name
    /// is always complete; the temporary file is removed when anything fails.
    /// </summary>
    public void WriteNew(string path, byte[] data)
    {
        if (File.Exists(path) || Directory.Exists(path))
        {
            throw new FileOperationException($"{game.ToRelative(path)} が既にあります。", "既にあります", accessDenied: false);
        }

        var temp = path + TempSuffix;
        WriteTemp(temp, data);
        try
        {
            File.Move(temp, path, overwrite: false);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            var failure = Fail(ex, path, target: path);
            TryDeleteFile(temp);
            throw failure;
        }
    }

    /// <summary>Writes a file through a temporary file that then replaces it in one step (readers see the old or the new content).</summary>
    public void Replace(string path, byte[] data)
    {
        var temp = path + TempSuffix;
        WriteTemp(temp, data);
        try
        {
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            var failure = Fail(ex, path, target: path);
            TryDeleteFile(temp);
            throw failure;
        }
    }

    /// <summary>Deletes a file of this tool, clearing its read-only attribute first. A missing file is fine.</summary>
    public void DeleteFile(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                throw new FileOperationException($"同じ名前のフォルダがあるため、削除できません: {game.ToRelative(path)}", "フォルダです", accessDenied: false);
            }

            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }

            File.Delete(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // already gone
        }
        catch (Exception ex) when (ex is not FileOperationException && IsFileError(ex))
        {
            throw Fail(ex, path);
        }
    }

    /// <summary>Deletes a file of this tool if it exists; returns false (and logs why) when it could not be deleted.</summary>
    public bool TryDeleteFile(string path)
    {
        if (!File.Exists(path))
        {
            return true;
        }

        try
        {
            DeleteFile(path);
            return true;
        }
        catch (FileOperationException ex)
        {
            log($"Could not delete {path}: {ex.Message}");
            return false;
        }
    }

    /// <summary>Temporary files of this tool directly in the ja-JP and fonts folders.</summary>
    public IReadOnlyList<string> FindTempFiles()
    {
        var result = new List<string>();
        foreach (var folder in new[] { game.TargetLocaleDirectory, game.FontsDirectory })
        {
            try
            {
                if (Directory.Exists(folder))
                {
                    result.AddRange(Directory.EnumerateFiles(folder).Where(IsTemp));
                }
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                throw Fail(ex, folder);
            }
        }

        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    private static int Win32Error(Exception ex) =>
        (ex.HResult & unchecked((int)0xFFFF0000)) == unchecked((int)0x80070000) ? ex.HResult & 0xFFFF : 0;

    private static bool IsReadOnly(string path)
    {
        try
        {
            return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            return false;
        }
    }

    private void WriteTemp(string temp, byte[] data)
    {
        try
        {
            using var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None);
            stream.Write(data);
            stream.Flush(flushToDisk: true);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            var failure = Fail(ex, temp, target: temp);
            TryDeleteFile(temp);
            throw failure;
        }
    }
}

/// <summary>
/// Moves installed files aside (renames them in place, read-only attribute cleared) so that an operation can still be
/// undone: <see cref="PutBack"/> renames them back with their attributes, <see cref="Delete"/> removes them for good.
/// A file held open by another program cannot be renamed, so nothing is deleted unless every file could be moved.
/// </summary>
internal sealed class MovedAside
{
    private readonly GameFiles files;
    private readonly string? putBackLast;
    private readonly List<(string Path, string Aside, FileAttributes Attributes)> moved = new();

    /// <param name="files">The file operations.</param>
    /// <param name="putBackLast">
    /// The file that makes the game list the language (config.json): <see cref="PutBack"/> renames it back last, and only
    /// when every other file could be renamed back (otherwise the game would list a language whose text or fonts are missing).
    /// </param>
    public MovedAside(GameFiles files, string? putBackLast = null)
    {
        this.files = files;
        this.putBackLast = putBackLast;
    }

    public void Move(string path)
    {
        var aside = path + GameFiles.AsideSuffix;
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            throw files.Fail(ex, path);
        }

        try
        {
            File.Move(path, aside, overwrite: false);
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            var failure = files.Fail(ex, path, target: aside);
            RestoreAttributes(path, attributes);
            throw failure;
        }

        moved.Add((path, aside, attributes));
    }

    /// <summary>
    /// Renames every moved file back, the last moved first. Returns the files that could not be put back, by the name
    /// they still have (<c>&lt;name&gt;.old.atejp-tmp</c>); the file to put back last stays aside (and is listed) when
    /// any other one could not be put back.
    /// </summary>
    public IReadOnlyList<string> PutBack()
    {
        var failed = new List<string>();
        var last = putBackLast is null ? -1 : moved.FindIndex(m => GameLocation.SamePath(m.Path, putBackLast));
        for (var i = moved.Count - 1; i >= 0; i--)
        {
            if (i != last)
            {
                PutBack(moved[i], failed);
            }
        }

        if (last >= 0)
        {
            if (failed.Count == 0)
            {
                PutBack(moved[last], failed);
            }
            else
            {
                files.Log($"Left {moved[last].Path} aside: not every other file could be put back");
                failed.Add(moved[last].Aside);
            }
        }

        moved.Clear();
        return failed;
    }

    /// <summary>Deletes the moved files. Returns the (renamed) files that could not be deleted.</summary>
    /// <param name="logAs">Start of the log line for each deleted file ("Removed", or "Removed the previous" when it was replaced).</param>
    public IReadOnlyList<string> Delete(string logAs = "Removed")
    {
        var failed = new List<string>();
        foreach (var (path, aside, _) in moved)
        {
            if (files.TryDeleteFile(aside))
            {
                files.Log($"{logAs} {path}");
            }
            else
            {
                failed.Add(aside);
            }
        }

        moved.Clear();
        return failed;
    }

    private void PutBack((string Path, string Aside, FileAttributes Attributes) file, List<string> failed)
    {
        try
        {
            File.Move(file.Aside, file.Path, overwrite: false);
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            files.Log($"Could not put back {file.Path}: {ex.Message}");
            failed.Add(file.Aside);
            return;
        }

        RestoreAttributes(file.Path, file.Attributes);
    }

    private void RestoreAttributes(string path, FileAttributes attributes)
    {
        try
        {
            File.SetAttributes(path, attributes);
        }
        catch (Exception ex) when (GameFiles.IsFileError(ex))
        {
            files.Log($"Could not restore the attributes of {path}: {ex.Message}");
        }
    }
}
