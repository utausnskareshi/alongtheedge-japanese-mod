using System.Text;

namespace AlongTheEdgeJP;

/// <summary>
/// The command line of a restart as administrator. Kept free of WinForms so that it is unit-tested (the test project
/// compiles this file directly).
/// </summary>
internal static class RestartArguments
{
    /// <summary>Passed when the tool restarts itself as administrator: wait until the previous instance has closed.</summary>
    public const string Restarted = "--restarted";

#if DEBUG
    /// <summary>Debug builds only: work on a copy of the game (never available in the released exe).</summary>
    public const string GameOption = "--game";
#endif

    /// <summary>The arguments of the restarted process, quoted for the Windows command line.</summary>
    /// <param name="args">The arguments this process was started with.</param>
    public static string Build(IReadOnlyList<string> args)
    {
        var result = new List<string> { Restarted };
#if DEBUG
        // The restarted process must work on the same copy of the game: without --game, it would find the real
        // installation through Steam (and an administrator would then change that one).
        if (GameFolder(args) is { } folder)
        {
            result.Add(GameOption);
            result.Add(folder);
        }
#endif
        return string.Join(" ", result.Select(Quote));
    }

#if DEBUG
    /// <summary>Debug builds only: the folder given with --game (the first one), or null.</summary>
    public static string? GameFolder(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == GameOption)
            {
                return i + 1 < args.Count ? args[i + 1] : null;
            }
        }

        return null;
    }
#endif

    /// <summary>
    /// One argument for the Windows command line: quoted when needed, with the backslashes before a quote doubled, so that
    /// the new process reads it back unchanged (e.g. a folder that ends with a backslash).
    /// </summary>
    private static string Quote(string argument)
    {
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0)
        {
            return argument;
        }

        var quoted = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            quoted.Append('\\', c == '"' ? (backslashes * 2) + 1 : backslashes).Append(c);
            backslashes = 0;
        }

        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }
}
