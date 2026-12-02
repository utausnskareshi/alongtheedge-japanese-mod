using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;

namespace AlongTheEdgeJP;

internal static class AppInfo
{
    public const string Title = "Along the Edge 日本語化パッチ";

    public static string Version { get; } =
        (typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0")
        .Split('+')[0];

    /// <summary>Set through &lt;RepositoryUrl&gt; in Directory.Build.props; empty until the repository exists.</summary>
    public static string? RepositoryUrl { get; } =
        typeof(AppInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "RepositoryUrl")?.Value is { Length: > 0 } url ? url : null;

    /// <summary>Folder of the exe (works for single-file publish, unlike Assembly.Location).</summary>
    public static string ExeDirectory { get; } = AppContext.BaseDirectory;

    /// <summary>True when the process runs elevated (as administrator).</summary>
    public static bool IsAdministrator { get; } = CheckAdministrator();

    /// <summary>One log line about the environment, for problem reports.</summary>
    public static string DescribeEnvironment(IReadOnlyCollection<string> args) =>
        $"Environment: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture}), " +
        $"{RuntimeInformation.FrameworkDescription} ({RuntimeInformation.ProcessArchitecture}), " +
        $"administrator: {(IsAdministrator ? "yes" : "no")}, culture: {System.Globalization.CultureInfo.CurrentUICulture.Name}, " +
        $"exe: {Environment.ProcessPath}" + (args.Count > 0 ? $", args: {string.Join(" ", args)}" : string.Empty);

    private static bool CheckAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (SecurityException)
        {
            return false;
        }
    }
}
