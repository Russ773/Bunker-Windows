using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Bunker;

/// <summary>
/// Lets only one Bunker run at a time (per Windows user and data folder). Starting it again brings the running one to the front,
/// even if it is hidden in the tray, and the new copy quits.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show;
    private RegisteredWaitHandle? _listener;
    private EventWaitHandle? _quit;
    private RegisteredWaitHandle? _quitListener;

    private readonly string _dataFolder;

    private SingleInstance(Mutex mutex, EventWaitHandle show, string dataFolder) { _mutex = mutex; _show = show; _dataFolder = dataFolder; }

    /// <summary>
    /// Names are made from the data folder, so a copy pointed at a different folder (the test hooks do this) is a separate Bunker.
    /// </summary>
    internal static string Name(string dataFolder) =>
        "Bunker-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dataFolder.TrimEnd('\\', '/').ToLowerInvariant())))[..16];

    /// <summary>
    /// Returns null when Bunker is already running (after asking that copy to come to the front). With <paramref name="waitForPrevious"/>
    /// the old copy is given a few seconds to finish first, for a restart that Bunker started itself.
    /// </summary>
    public static SingleInstance? TryStart(string dataFolder, bool waitForPrevious = false)
    {
        var name = Name(dataFolder);
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + name + "-show"); // created first so a signal sent while the first copy is still starting is not lost
        var mutex = new Mutex(false, "Local\\" + name);
        bool owned;
        try { owned = mutex.WaitOne(waitForPrevious ? TimeSpan.FromSeconds(10) : TimeSpan.Zero); }
        catch (AbandonedMutexException) { owned = true; } // the previous copy was killed, which is fine
        if (owned) return new SingleInstance(mutex, show, dataFolder);

        AllowSetForegroundWindow(-1); // this launch has the user's click behind it, so let the running copy take the focus
        show.Set();
        show.Dispose();
        mutex.Dispose();
        return null;
    }

    /// <summary>Calls <paramref name="onSecondLaunch"/> (on a pool thread) each time Bunker is started again.</summary>
    public void Listen(Action onSecondLaunch) =>
        _listener = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => onSecondLaunch(), null, Timeout.Infinite, false);

    /// <summary>
    /// The name of the signal the uninstaller sends to close the installed copy. Only the installed copy listens: uninstalling the old
    /// installed version must never close a Microsoft Store copy that shares the same settings folder.
    /// </summary>
    internal static string QuitName(string dataFolder) => "Local\\" + Name(dataFolder) + "-quit-installed";

    /// <summary>Calls <paramref name="onUninstall"/> (on a pool thread) when the uninstaller asks this copy to close.</summary>
    public void ListenForUninstall(Action onUninstall)
    {
        _quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitName(_dataFolder));
        _quitListener = ThreadPool.RegisterWaitForSingleObject(_quit, (_, _) => onUninstall(), null, Timeout.Infinite, true);
    }

    /// <summary>
    /// Bunker.exe --close-for-uninstall, run by the uninstaller before it deletes anything (Windows can't delete a running program).
    /// Asks the copy installed in this folder to quit, waits up to 10 seconds, and ends it if it is still running. Copies elsewhere,
    /// such as the Microsoft Store one, are not touched. Always returns 0 so the uninstall carries on.
    /// </summary>
    public static int CloseForUninstall(string dataFolder)
    {
        try
        {
            using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitName(dataFolder))) quit.Set();
            var folder = Path.GetDirectoryName(Environment.ProcessPath);
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (RunningHere(folder).Count > 0 && DateTime.UtcNow < deadline) Thread.Sleep(250);
            foreach (var p in RunningHere(folder))
            {
                try { p.Kill(); p.WaitForExit(5000); } catch { }
            }
        }
        catch { }
        return 0;
    }

    /// <summary>Other Bunker processes started from <paramref name="folder"/> (not this one, and not copies installed elsewhere).</summary>
    private static List<System.Diagnostics.Process> RunningHere(string? folder)
    {
        var found = new List<System.Diagnostics.Process>();
        if (string.IsNullOrEmpty(folder)) return found;
        var self = Environment.ProcessId;
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("Bunker"))
        {
            try
            {
                if (p.Id != self && !p.HasExited && p.MainModule?.FileName is { } path
                    && string.Equals(Path.GetDirectoryName(path), folder, StringComparison.OrdinalIgnoreCase)) found.Add(p);
            }
            catch { } // gone, or not ours to look at
        }
        return found;
    }

    public void Dispose()
    {
        _quitListener?.Unregister(null);
        _quit?.Dispose();
        _listener?.Unregister(null);
        _show.Dispose();
        try { _mutex.ReleaseMutex(); } catch { }
        _mutex.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
