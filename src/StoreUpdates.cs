using System.Diagnostics;
using System.Drawing;

namespace Bunker;

/// <summary>What asking the Microsoft Store for an update found.</summary>
public enum StoreCheckOutcome { UpToDate, UpdateAvailable, Failed }

public sealed record StoreCheckResult(StoreCheckOutcome Outcome, string? Error = null)
{
    /// <summary>The words for Settings → Updates after "Check for updates" was pressed.</summary>
    public string Message => Outcome switch
    {
        StoreCheckOutcome.UpToDate => "You're up to date.",
        StoreCheckOutcome.UpdateAvailable => "Update available in the Microsoft Store.",
        _ => "Couldn't reach the Microsoft Store" + (string.IsNullOrWhiteSpace(Error) ? "." : ": " + Error),
    };
}

public enum StoreInstallOutcome { Installed, Cancelled, NothingToInstall, Failed }

/// <summary>Where updates come from. The real one asks the Microsoft Store; tests use a stand-in.</summary>
public interface IStoreUpdateSource
{
    /// <summary>How many updates the Store has for Bunker (0 when up to date). Throws if the Store can't be asked.</summary>
    Task<int> CountUpdatesAsync(CancellationToken token);

    /// <summary>Asks the Store to download and install the updates. The Store shows its own progress and closes Bunker to install.</summary>
    Task<StoreInstallOutcome> InstallAsync();
}

/// <summary>
/// The Store version of Bunker has no updater of its own: the Store updates it, but only if automatic app updates are on. This asks the Store
/// (never GitHub, which has new versions days before the Store passes them) whether an update is waiting, at most once a day at start-up, and
/// whenever "Check for updates" is pressed.
/// </summary>
public sealed class StoreUpdateChecker
{
    public const string ProductId = "9PL3409LVH1R";
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    private readonly IStoreUpdateSource _source;
    private readonly AppSettings _settings;
    private readonly Action _save;

    /// <param name="save">How to store the settings after a check; defaults to saving the settings file (tests pass their own).</param>
    public StoreUpdateChecker(IStoreUpdateSource source, AppSettings settings, Action? save = null)
    {
        _source = source;
        _settings = settings;
        _save = save ?? settings.Save;
    }

    /// <summary>Whether to ask the Store at start-up: reminders on, and the last successful check over a day ago (or in the future: the clock moved).</summary>
    public static bool DueAtStartup(AppSettings s, DateTime nowUtc) =>
        s.StoreUpdateReminders && (s.LastStoreUpdateCheckUtc is not { } last || nowUtc - last >= Interval || last > nowUtc);

    /// <summary>Asks the Store. A check that worked is remembered, so start-up waits a day before asking again; one that failed is tried next time.</summary>
    public async Task<StoreCheckResult> CheckAsync(DateTime nowUtc, CancellationToken token = default)
    {
        try
        {
            var count = await _source.CountUpdatesAsync(token);
            _settings.LastStoreUpdateCheckUtc = nowUtc;
            try { _save(); } catch { /* the check still counts for this run */ }
            return new StoreCheckResult(count > 0 ? StoreCheckOutcome.UpdateAvailable : StoreCheckOutcome.UpToDate);
        }
        catch (Exception e) { return new StoreCheckResult(StoreCheckOutcome.Failed, e.Message); }
    }

    public Task<StoreInstallOutcome> InstallAsync() => _source.InstallAsync();

    /// <summary>
    /// A checker for this copy of Bunker, or null when it did not come from the Store (the installed version has its own updater).
    /// Debug builds are never Store copies; BUNKER_TEST_STOREUPDATE gives them a stand-in for testing.
    /// </summary>
    public static StoreUpdateChecker? Create(AppSettings settings, Func<IntPtr> window)
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("BUNKER_TEST_STOREUPDATE") is { Length: > 0 } mode) return new StoreUpdateChecker(new FakeStoreSource(mode), settings);
        return null;
#else
        return Updater.IsStoreVersion ? new StoreUpdateChecker(new WindowsStoreSource(window), settings) : null;
#endif
    }

    /// <summary>Opens Bunker's page in the Microsoft Store app, where the update can be installed by hand.</summary>
    public static void OpenStorePage()
    {
        try { Process.Start(new ProcessStartInfo($"ms-windows-store://pdp/?productid={ProductId}") { UseShellExecute = true }); }
        catch { /* nothing more can be done */ }
    }

    /// <summary>Installs through the Store, and opens the Store page if that didn't work (but not if it was cancelled).</summary>
    public async Task<StoreInstallOutcome> InstallOrOpenStoreAsync()
    {
        StoreInstallOutcome outcome;
        try { outcome = await InstallAsync(); }
        catch { outcome = StoreInstallOutcome.Failed; }
        if (outcome is StoreInstallOutcome.Failed or StoreInstallOutcome.NothingToInstall) OpenStorePage();
        return outcome;
    }
}

/// <summary>Asks the real Microsoft Store, for the copy of Bunker that was installed from it.</summary>
public sealed class WindowsStoreSource : IStoreUpdateSource
{
    private readonly Func<IntPtr> _window;
    private Windows.Services.Store.StoreContext? _context;

    /// <param name="window">The main window: a desktop app must tell the Store which window owns the dialogs it shows.</param>
    public WindowsStoreSource(Func<IntPtr> window) => _window = window;

    private Windows.Services.Store.StoreContext Context()
    {
        if (_context is not null) return _context;
        _context = Windows.Services.Store.StoreContext.GetDefault();
        var hwnd = _window();
        if (hwnd != IntPtr.Zero) WinRT.Interop.InitializeWithWindow.Initialize(_context, hwnd);
        return _context;
    }

    public async Task<int> CountUpdatesAsync(CancellationToken token)
    {
        var ask = Context().GetAppAndOptionalStorePackageUpdatesAsync().AsTask(token);
        var updates = await ask.WaitAsync(TimeSpan.FromSeconds(20), token);
        return updates.Count;
    }

    public async Task<StoreInstallOutcome> InstallAsync()
    {
        var updates = await Context().GetAppAndOptionalStorePackageUpdatesAsync();
        if (updates.Count == 0) return StoreInstallOutcome.NothingToInstall;
        var result = await Context().RequestDownloadAndInstallStorePackageUpdatesAsync(updates);
        return result.OverallState switch
        {
            Windows.Services.Store.StorePackageUpdateState.Completed => StoreInstallOutcome.Installed,
            Windows.Services.Store.StorePackageUpdateState.Canceled => StoreInstallOutcome.Cancelled,
            _ => StoreInstallOutcome.Failed,
        };
    }
}

#if DEBUG
/// <summary>Test stand-in (debug builds only), chosen with BUNKER_TEST_STOREUPDATE=available, uptodate or offline.</summary>
public sealed class FakeStoreSource : IStoreUpdateSource
{
    private readonly string _mode;
    public FakeStoreSource(string mode) => _mode = mode;
    public async Task<int> CountUpdatesAsync(CancellationToken token)
    {
        await Task.Delay(400, token);
        return _mode switch { "available" => 1, "offline" => throw new InvalidOperationException("No internet connection"), _ => 0 };
    }
    public Task<StoreInstallOutcome> InstallAsync() => Task.FromResult(StoreInstallOutcome.Cancelled);
}
#endif

public enum StoreReminderChoice { Later, UpdateNow, DontRemind }

/// <summary>"An update for Bunker is ready in the Microsoft Store." with Update now, Later and Don't remind me.</summary>
public sealed class StoreUpdateForm : Form
{
    public StoreReminderChoice Choice { get; private set; } = StoreReminderChoice.Later;

    public StoreUpdateForm()
    {
        Theme.Apply(this);
        Text = "Update available";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;

        var update = Theme.PrimaryButton("Update now");
        var later = Theme.GhostButton("Later");
        var never = Theme.GhostButton("Don't remind me");
        never.Width = 150;

        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(28, 22, 28, 16) };
        flow.Controls.Add(new Label { Text = "An update for Bunker is ready in the Microsoft Store.", Font = Theme.Semibold, ForeColor = Theme.Text, AutoSize = true, MaximumSize = new Size(444, 0) });
        flow.Controls.Add(new Label
        {
            Text = $"You have version {Updater.CurrentVersion}. Update now asks the Store to install it; Bunker closes while it does. " +
                   "To get updates without being asked, turn on automatic app updates in the Microsoft Store's settings.",
            ForeColor = Theme.Muted, AutoSize = true, MaximumSize = new Size(444, 0), Margin = new Padding(0, 10, 0, 0),
        });
        flow.Controls.Add(new Label { Text = "You can check again any time in Settings → Updates.", ForeColor = Theme.Muted, Font = Theme.Small, AutoSize = true, Margin = new Padding(0, 10, 0, 0) });

        var bar = new FlowLayoutPanel { Width = 444, Height = 48, Margin = new Padding(0, 16, 0, 0), BackColor = Theme.Bg };
        update.Margin = later.Margin = new Padding(0, 0, 8, 0);
        never.Margin = new Padding(0);
        bar.Controls.AddRange(new Control[] { update, later, never });
        flow.Controls.Add(bar);

        Controls.Add(flow);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 4, BackColor = Theme.Accent });
        AcceptButton = update;
        CancelButton = later;
        ClientSize = new Size(500, 250);

        update.Click += (_, _) => Finish(StoreReminderChoice.UpdateNow);
        later.Click += (_, _) => Finish(StoreReminderChoice.Later);
        never.Click += (_, _) => Finish(StoreReminderChoice.DontRemind);
    }

    private void Finish(StoreReminderChoice choice)
    {
        Choice = choice;
        DialogResult = DialogResult.OK;
        Close();
    }
}
