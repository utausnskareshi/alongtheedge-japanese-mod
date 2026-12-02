using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AlongTheEdgeJP;

/// <summary>
/// Allows one running patcher per Windows session (two windows changing the same game folder would get in each other's
/// way). A second start brings the running window to the front instead.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\AlongTheEdgeJP-Patcher-5B0E2C7A";
    private const int SwRestore = 9;

    /// <summary>How long a restart as administrator waits for the previous instance to close.</summary>
    private static readonly TimeSpan RestartWait = TimeSpan.FromSeconds(15);

    /// <summary>How often a lock that cannot be opened is tried again while waiting.</summary>
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMilliseconds(200);

    private readonly Mutex mutex;

    private SingleInstance(Mutex mutex) => this.mutex = mutex;

    /// <summary>
    /// Takes the instance lock, or returns null when another instance holds it. <paramref name="waitForPrevious"/> is set
    /// when this tool restarted itself as administrator: the previous instance is closing and releases the lock soon.
    /// </summary>
    public static SingleInstance? TryAcquire(bool waitForPrevious) => TryAcquire(MutexName, waitForPrevious ? RestartWait : TimeSpan.Zero);

    /// <summary>
    /// Takes the lock <paramref name="name"/>, waiting up to <paramref name="wait"/> for the instance that holds it to end.
    /// A lock this process may not open (created by an instance running as another user, e.g. an administrator account
    /// entered in the UAC prompt) also means another instance; while waiting, it is tried again until that one has closed.
    /// </summary>
    internal static SingleInstance? TryAcquire(string name, TimeSpan wait)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            Mutex mutex;
            bool createdNew;
            try
            {
                mutex = new Mutex(initiallyOwned: true, name, out createdNew);
            }
            catch (UnauthorizedAccessException)
            {
                if (clock.Elapsed >= wait)
                {
                    return null;
                }

                Thread.Sleep(RetryInterval);
                continue;
            }

            if (createdNew)
            {
                return new SingleInstance(mutex);
            }

            try
            {
                var left = wait - clock.Elapsed;
                if (mutex.WaitOne(left > TimeSpan.Zero ? left : TimeSpan.Zero))
                {
                    return new SingleInstance(mutex);
                }
            }
            catch (AbandonedMutexException)
            {
                // The previous instance ended without releasing the lock; this process owns it now.
                return new SingleInstance(mutex);
            }

            mutex.Dispose();
            return null;
        }
    }

    /// <summary>Brings the window of the other running instance to the front. False when no window was found.</summary>
    public static bool ActivateOther()
    {
        using var current = Process.GetCurrentProcess();
        var others = Process.GetProcessesByName(current.ProcessName);
        try
        {
            foreach (var other in others.Where(p => p.Id != current.Id))
            {
                var window = other.MainWindowHandle;
                if (window == IntPtr.Zero)
                {
                    continue;
                }

                if (IsIconic(window))
                {
                    ShowWindow(window, SwRestore);
                }

                SetForegroundWindow(window);
                return true;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AppLog.Write($"Could not activate the running instance: {ex.Message}");
        }
        finally
        {
            foreach (var other in others)
            {
                other.Dispose();
            }
        }

        return false;
    }

    public void Dispose()
    {
        try
        {
            mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Not owned (cannot happen after TryAcquire); nothing to release.
        }

        mutex.Dispose();
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);
}
