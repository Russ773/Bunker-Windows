using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Bunker;

public enum StartupState
{
    Off,
    On,
    /// <summary>Switched off in Windows (Task Manager or Settings → Apps → Startup). Only the user can turn it back on there.</summary>
    BlockedByUser,
    /// <summary>A work or school policy decides, or Windows would not say.</summary>
    Unavailable,
}

/// <summary>
/// Starting Bunker when you sign in to Windows. The installed program adds a normal startup entry for your account; the Microsoft Store
/// version cannot do that (its registry writes are private to the app), so it uses the startup task Windows gives packaged apps.
/// Windows itself is the record of whether it is on, so Task Manager's Startup tab and Bunker's tick box always agree.
/// </summary>
public static class WindowsStartup
{
    /// <summary>Added to the startup command, so Bunker knows it was started by Windows and can stay in the tray.</summary>
    public const string Argument = "--startup";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "Bunker";
    internal const string TaskId = "BunkerStartup"; // matches the StartupTask in msix\AppxManifest.xml

    // ------------------------------------------------------------------ what kind of install is running

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int length, char[]? name);

    private static bool? _packaged;

    /// <summary>True when running from the Microsoft Store package.</summary>
    public static bool IsPackaged => _packaged ??= Detect();

    private static bool Detect()
    {
        try { var length = 0; return GetCurrentPackageFullName(ref length, null) != 15700; } // APPMODEL_ERROR_NO_PACKAGE
        catch { return false; }
    }

    // ------------------------------------------------------------------ was this run started by Windows?

    internal static bool HasStartupArgument(IEnumerable<string> args) => args.Any(a => string.Equals(a, Argument, StringComparison.OrdinalIgnoreCase));

    /// <summary>True when Windows started Bunker at sign-in (rather than you opening it).</summary>
    public static bool StartedByWindows(string[] args)
    {
        if (HasStartupArgument(args)) return true;
        if (!IsPackaged) return false;
        try { return Windows.ApplicationModel.AppInstance.GetActivatedEventArgs()?.Kind == Windows.ApplicationModel.Activation.ActivationKind.StartupTask; }
        catch { return false; } // cannot tell: open normally rather than hide
    }

    // ------------------------------------------------------------------ the startup entry for the installed program

    internal static string Command(string exePath) => $"\"{exePath}\" {Argument}";

    internal static StartupState ReadRun(string runKey, string approvedKey, string name)
    {
        using var run = Registry.CurrentUser.OpenSubKey(runKey);
        if (run?.GetValue(name) is not string) return StartupState.Off;
        using var approved = Registry.CurrentUser.OpenSubKey(approvedKey);
        // Task Manager records "disabled" as a value whose first byte is odd (03); enabled is 02 or 06.
        if (approved?.GetValue(name) is byte[] { Length: > 0 } flag && (flag[0] & 1) == 1) return StartupState.BlockedByUser;
        return StartupState.On;
    }

    internal static void WriteRun(string runKey, string approvedKey, string name, string exePath, bool on)
    {
        if (on)
        {
            using var run = Registry.CurrentUser.CreateSubKey(runKey);
            run.SetValue(name, Command(exePath));
            using var approved = Registry.CurrentUser.OpenSubKey(approvedKey, writable: true);
            approved?.DeleteValue(name, throwOnMissingValue: false); // a switch-off in Task Manager is the user choosing again
        }
        else
        {
            using var run = Registry.CurrentUser.OpenSubKey(runKey, writable: true);
            run?.DeleteValue(name, throwOnMissingValue: false);
            using var approved = Registry.CurrentUser.OpenSubKey(approvedKey, writable: true);
            approved?.DeleteValue(name, throwOnMissingValue: false);
        }
    }

    // ------------------------------------------------------------------ the public face

    public static async Task<StartupState> GetAsync()
    {
        try
        {
            if (!IsPackaged) return ReadRun(RunKey, ApprovedKey, ValueName);
            var task = await Windows.ApplicationModel.StartupTask.GetAsync(TaskId);
            return Map(task.State);
        }
        catch { return StartupState.Unavailable; }
    }

    public static async Task<StartupState> SetAsync(bool on)
    {
        try
        {
            if (!IsPackaged)
            {
                WriteRun(RunKey, ApprovedKey, ValueName, Environment.ProcessPath ?? "", on);
                return ReadRun(RunKey, ApprovedKey, ValueName);
            }
            var task = await Windows.ApplicationModel.StartupTask.GetAsync(TaskId);
            if (on) return Map(await task.RequestEnableAsync());
            task.Disable();
            return Map(task.State);
        }
        catch { return StartupState.Unavailable; }
    }

    private static StartupState Map(Windows.ApplicationModel.StartupTaskState state) => state switch
    {
        Windows.ApplicationModel.StartupTaskState.Enabled or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy => StartupState.On,
        Windows.ApplicationModel.StartupTaskState.Disabled => StartupState.Off,
        Windows.ApplicationModel.StartupTaskState.DisabledByUser => StartupState.BlockedByUser,
        _ => StartupState.Unavailable,
    };

    /// <summary>Wording for the line under the tick box, or null when there is nothing to say.</summary>
    public static string? Note(StartupState state) => state switch
    {
        StartupState.BlockedByUser => "Windows has Bunker switched off. Turn it on in Windows Settings → Apps → Startup.",
        StartupState.Unavailable => "Windows would not allow this change (it may be controlled by your organisation).",
        _ => null,
    };
}
