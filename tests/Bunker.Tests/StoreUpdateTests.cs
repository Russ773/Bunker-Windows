using Bunker;
using Xunit;

/// <summary>Reminding Microsoft Store users about updates: once a day at most, only when turned on, and quiet when the Store can't be asked.</summary>
public class StoreUpdateTests
{
    private static readonly DateTime Now = new(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);

    private sealed class FakeStore : IStoreUpdateSource
    {
        public int Updates;
        public Exception? Fail;
        public StoreInstallOutcome Install = StoreInstallOutcome.Installed;
        public bool InstallThrows;
        public int Asked;
        public Task<int> CountUpdatesAsync(CancellationToken token)
        {
            Asked++;
            return Fail is null ? Task.FromResult(Updates) : Task.FromException<int>(Fail);
        }
        public Task<StoreInstallOutcome> InstallAsync() => InstallThrows ? throw new InvalidOperationException("no") : Task.FromResult(Install);
    }

    private static (StoreUpdateChecker checker, AppSettings settings, FakeStore store, Func<int> saves) Make()
    {
        var settings = new AppSettings();
        var store = new FakeStore();
        var saves = 0;
        return (new StoreUpdateChecker(store, settings, () => saves++), settings, store, () => saves);
    }

    [Fact]
    public void Reminders_are_on_by_default_and_the_first_start_asks()
    {
        var s = new AppSettings();
        Assert.True(s.StoreUpdateReminders);
        Assert.Null(s.LastStoreUpdateCheckUtc);
        Assert.True(StoreUpdateChecker.DueAtStartup(s, Now));
    }

    [Fact]
    public void Start_up_asks_at_most_once_a_day()
    {
        var s = new AppSettings { LastStoreUpdateCheckUtc = Now.AddHours(-23) };
        Assert.False(StoreUpdateChecker.DueAtStartup(s, Now));
        s.LastStoreUpdateCheckUtc = Now.AddHours(-24);
        Assert.True(StoreUpdateChecker.DueAtStartup(s, Now));
        s.LastStoreUpdateCheckUtc = Now.AddDays(3); // the clock went backwards: don't wait days
        Assert.True(StoreUpdateChecker.DueAtStartup(s, Now));
    }

    [Fact]
    public void Turning_reminders_off_stops_the_start_up_check()
    {
        var s = new AppSettings { StoreUpdateReminders = false };
        Assert.False(StoreUpdateChecker.DueAtStartup(s, Now));
    }

    [Fact]
    public async Task An_update_in_the_Store_is_reported_and_the_check_time_saved()
    {
        var (checker, settings, store, saves) = Make();
        store.Updates = 1;
        var result = await checker.CheckAsync(Now);
        Assert.Equal(StoreCheckOutcome.UpdateAvailable, result.Outcome);
        Assert.Equal("Update available in the Microsoft Store.", result.Message);
        Assert.Equal(Now, settings.LastStoreUpdateCheckUtc);
        Assert.Equal(1, saves());
        Assert.False(StoreUpdateChecker.DueAtStartup(settings, Now.AddHours(1)));
    }

    [Fact]
    public async Task No_update_says_you_are_up_to_date()
    {
        var (checker, _, _, _) = Make();
        var result = await checker.CheckAsync(Now);
        Assert.Equal(StoreCheckOutcome.UpToDate, result.Outcome);
        Assert.Equal("You're up to date.", result.Message);
    }

    [Fact]
    public async Task When_the_Store_cannot_be_asked_nothing_is_saved_so_the_next_start_tries_again()
    {
        var (checker, settings, store, saves) = Make();
        store.Fail = new InvalidOperationException("No internet connection");
        var result = await checker.CheckAsync(Now);
        Assert.Equal(StoreCheckOutcome.Failed, result.Outcome);
        Assert.Equal("Couldn't reach the Microsoft Store: No internet connection", result.Message);
        Assert.Null(settings.LastStoreUpdateCheckUtc);
        Assert.Equal(0, saves());
        Assert.True(StoreUpdateChecker.DueAtStartup(settings, Now));
    }

    [Theory]
    [InlineData(StoreInstallOutcome.Installed, false, StoreInstallOutcome.Installed)]
    [InlineData(StoreInstallOutcome.Cancelled, false, StoreInstallOutcome.Cancelled)]
    [InlineData(StoreInstallOutcome.Failed, false, StoreInstallOutcome.Failed)]
    [InlineData(StoreInstallOutcome.Installed, true, StoreInstallOutcome.Failed)]
    public async Task Installing_reports_what_the_Store_did_and_a_crash_counts_as_failed(StoreInstallOutcome store, bool throws, StoreInstallOutcome expected)
    {
        var (checker, _, fake, _) = Make();
        fake.Install = store;
        fake.InstallThrows = throws;
        // InstallOrOpenStoreAsync would also open the Store page on failure; tests call the plain install to keep that window shut.
        StoreInstallOutcome got;
        try { got = await checker.InstallAsync(); } catch { got = StoreInstallOutcome.Failed; }
        Assert.Equal(expected, got);
    }

    [Fact]
    public void The_installed_version_has_no_Store_checker()
    {
        // Tests run unpackaged and without BUNKER_TEST_STOREUPDATE, so the GitHub updater stays in charge.
        Environment.SetEnvironmentVariable("BUNKER_TEST_STOREUPDATE", null);
        Assert.Null(StoreUpdateChecker.Create(new AppSettings(), () => IntPtr.Zero));
    }
}
