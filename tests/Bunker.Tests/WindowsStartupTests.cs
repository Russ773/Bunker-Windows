using Bunker;
using Microsoft.Win32;
using Xunit;

public sealed class WindowsStartupTests : IDisposable
{
    // Test entries live under their own key, never the real Run key.
    private readonly string _root = @"Software\BunkerTests\" + Guid.NewGuid().ToString("N");
    private string Run => _root + @"\Run";
    private string Approved => _root + @"\Approved";
    private const string Name = "BunkerTest";

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(@"Software\BunkerTests", throwOnMissingSubKey: false);

    [Fact]
    public void The_startup_command_quotes_the_path_and_adds_the_argument()
    {
        Assert.Equal("\"C:\\Program Files\\Bunker\\Bunker.exe\" --startup", WindowsStartup.Command(@"C:\Program Files\Bunker\Bunker.exe"));
    }

    [Theory]
    [InlineData(true, "--startup")]
    [InlineData(true, "--STARTUP")]
    [InlineData(false, "--check-widget")]
    [InlineData(false, "startup")]
    public void Only_the_startup_argument_means_Windows_started_it(bool expected, string arg) =>
        Assert.Equal(expected, WindowsStartup.HasStartupArgument(new[] { "a.json", arg }));

    [Fact]
    public void No_arguments_means_you_opened_it()
    {
        Assert.False(WindowsStartup.HasStartupArgument(Array.Empty<string>()));
        Assert.False(WindowsStartup.StartedByWindows(Array.Empty<string>()));
    }

    [Fact]
    public void Nothing_is_set_until_it_is_turned_on()
    {
        Assert.Equal(StartupState.Off, WindowsStartup.ReadRun(Run, Approved, Name));
    }

    [Fact]
    public void Turning_it_on_and_off_adds_and_removes_the_entry()
    {
        WindowsStartup.WriteRun(Run, Approved, Name, @"C:\Bunker\Bunker.exe", on: true);
        Assert.Equal(StartupState.On, WindowsStartup.ReadRun(Run, Approved, Name));
        using (var key = Registry.CurrentUser.OpenSubKey(Run))
            Assert.Equal("\"C:\\Bunker\\Bunker.exe\" --startup", key!.GetValue(Name));

        WindowsStartup.WriteRun(Run, Approved, Name, @"C:\Bunker\Bunker.exe", on: false);
        Assert.Equal(StartupState.Off, WindowsStartup.ReadRun(Run, Approved, Name));
    }

    [Fact]
    public void Turning_it_on_again_points_the_entry_at_the_current_program()
    {
        WindowsStartup.WriteRun(Run, Approved, Name, @"C:\Old\Bunker.exe", on: true);
        WindowsStartup.WriteRun(Run, Approved, Name, @"C:\New\Bunker.exe", on: true);
        using var key = Registry.CurrentUser.OpenSubKey(Run);
        Assert.Equal("\"C:\\New\\Bunker.exe\" --startup", key!.GetValue(Name));
    }

    [Fact]
    public void A_switch_off_in_Task_Manager_is_reported_and_choosing_it_here_turns_it_back_on()
    {
        WindowsStartup.WriteRun(Run, Approved, Name, @"C:\Bunker\Bunker.exe", on: true);
        using (var approved = Registry.CurrentUser.CreateSubKey(Approved))
            approved.SetValue(Name, new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary); // how Task Manager records "Disabled"
        Assert.Equal(StartupState.BlockedByUser, WindowsStartup.ReadRun(Run, Approved, Name));

        WindowsStartup.WriteRun(Run, Approved, Name, @"C:\Bunker\Bunker.exe", on: true);
        Assert.Equal(StartupState.On, WindowsStartup.ReadRun(Run, Approved, Name));
    }

    [Fact]
    public void Task_Managers_enabled_marker_counts_as_on()
    {
        WindowsStartup.WriteRun(Run, Approved, Name, @"C:\Bunker\Bunker.exe", on: true);
        using (var approved = Registry.CurrentUser.CreateSubKey(Approved))
            approved.SetValue(Name, new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
        Assert.Equal(StartupState.On, WindowsStartup.ReadRun(Run, Approved, Name));
    }

    [Fact]
    public void Turning_it_off_when_it_was_never_on_is_harmless()
    {
        WindowsStartup.WriteRun(Run, Approved, Name, @"C:\Bunker\Bunker.exe", on: false);
        Assert.Equal(StartupState.Off, WindowsStartup.ReadRun(Run, Approved, Name));
    }

    [Fact]
    public void The_notes_say_what_to_do_only_when_there_is_something_to_do()
    {
        Assert.Null(WindowsStartup.Note(StartupState.On));
        Assert.Null(WindowsStartup.Note(StartupState.Off));
        Assert.Contains("Settings → Apps → Startup", WindowsStartup.Note(StartupState.BlockedByUser));
        Assert.NotNull(WindowsStartup.Note(StartupState.Unavailable));
    }

    [Fact]
    public void The_test_run_is_not_a_Store_package()
    {
        Assert.False(WindowsStartup.IsPackaged);
    }

    [Fact]
    public void The_Store_task_id_matches_the_manifest()
    {
        var manifest = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "msix", "AppxManifest.xml"));
        Assert.Contains($"TaskId=\"{WindowsStartup.TaskId}\"", manifest);
    }
}
