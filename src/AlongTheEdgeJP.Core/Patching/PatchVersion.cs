using System.Globalization;

namespace AlongTheEdgeJP.Core.Patching;

/// <summary>Compares the versions of this tool ("1.2.3"; a "-beta" or "+build" suffix is ignored).</summary>
internal static class PatchVersion
{
    /// <summary>Negative when <paramref name="a"/> is older, positive when newer, null when either cannot be read.</summary>
    public static int? Compare(string? a, string? b) =>
        TryParse(a, out var x) && TryParse(b, out var y) ? x.CompareTo(y) : null;

    private static bool TryParse(string? text, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        var core = text?.Split('-', '+')[0].Trim();
        if (string.IsNullOrEmpty(core))
        {
            return false;
        }

        var parts = core.Split('.');
        var numbers = new int[4];
        if (parts.Length > numbers.Length)
        {
            return false;
        }

        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
            {
                return false;
            }
        }

        version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }
}
