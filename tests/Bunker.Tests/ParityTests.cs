using System.Text.Json;
using Bunker;
using Xunit;

/// <summary>The features brought over from the Android app: bans for a set time, admin rights, group actions, combat log, alerts, reports, Discord, wipes and backups.</summary>
public class ParityTests
{
    private const string A = "76561198000000001", B = "76561198000000002";

    // ---------------------------------------------------------------- bans, rights, groups

    [Fact]
    public void A_timed_ban_adds_the_length_in_days_and_a_permanent_one_adds_nothing()
    {
        Assert.Equal($"banid {A} \"Vex\" \"aimbot\"", BanLength.Command(A, "Vex", "aimbot", null));
        Assert.Equal($"banid {A} \"Vex\" \"aimbot\" 7d", BanLength.Command(A, "Vex", "aimbot", 7));
        Assert.Equal($"banid {A} \"{A}\" \"Banned by admin\"", BanLength.Command(A, " ", "", 0));
        Assert.Equal("This bans the player for 1 day.", BanLength.Describe(1));
        Assert.Equal(new int?[] { null, 1, 3, 7, 14, 30 }, BanLength.Options.Select(o => o.Days));
    }

    [Fact]
    public void A_name_or_reason_with_quotes_cannot_break_out_of_the_ban_command()
    {
        var c = BanLength.Command(A, "Vex\" ; quit", "a\"b", 3);
        Assert.Equal($"banid {A} \"Vex' ; quit\" \"a'b\" 3d", c);
    }

    [Fact]
    public void Admin_rights_commands_match_the_android_app()
    {
        var c = AdminRights.Changes;
        Assert.Equal($"moderatorid {A} \"Vex\" \"Bunker\"", AdminRights.Command(c[0], A, "Vex"));
        Assert.Equal($"removemoderator {A}", AdminRights.Command(c[1], A, "Vex"));
        Assert.Equal($"ownerid {A} \"Vex\" \"Bunker\"", AdminRights.Command(c[2], A, "Vex"));
        Assert.True(c[2].Dangerous);
        Assert.Equal($"removeowner {A}", AdminRights.Command(c[3], A, "Vex"));
    }

    [Fact]
    public void Group_actions_skip_bad_ids_and_repeats_and_never_teleport_someone_to_themselves()
    {
        var ids = new[] { A, "not-an-id", B, A };
        Assert.Equal(new[] { $"kick \"{A}\" \"spam\"", $"kick \"{B}\" \"spam\"" }, GroupAction.Kick(ids, "spam"));
        Assert.Equal(new[] { $"kick \"{A}\" \"Kicked by admin\"", $"kick \"{B}\" \"Kicked by admin\"" }, GroupAction.Kick(ids, " "));
        Assert.Equal(new[] { $"mute \"{A}\"", $"mute \"{B}\"" }, GroupAction.Mute(ids, true));
        Assert.Equal(new[] { $"unmute \"{A}\"" }, GroupAction.Mute(new[] { A }, false));
        Assert.Equal(new[] { $"teleport \"{A}\" \"{B}\"" }, GroupAction.TeleportTo(ids, B));
        Assert.Empty(GroupAction.TeleportTo(ids, "x\" ; quit"));
    }

    // ---------------------------------------------------------------- combat log

    [Fact]
    public void The_combat_log_is_read_with_spaces_in_names()
    {
        var text = $"""
            time     attacker  id                 target    id                 weapon       ammo         area   distance  old_hp  new_hp  info    hits
            377.00s  Ash Grey  {A}  Vex       {B}  rifle.ak     riflebullet  head   105.7m    38.0    0.0     killed  1
            331.00s  Vex       {B}  Ash Grey  {A}  bow.hunting  arrow.wooden arm    19.2m     82.0    38.0            1
            """;
        var hits = CombatLog.Parse(text)!;
        Assert.Equal(2, hits.Count);
        Assert.Equal("Ash Grey", hits[0].Attacker);
        Assert.Equal(A, hits[0].AttackerId);
        Assert.Equal(B, hits[0].TargetId);
        Assert.True(hits[0].Headshot);
        Assert.Equal("105.7m", hits[0].Distance);
        Assert.Equal("killed", hits[0].Info);
        Assert.Equal("Ash Grey", hits[1].Target);
        Assert.Equal(331.0, hits[1].SecondsAgo);
        Assert.False(hits[1].Headshot);
    }

    [Fact]
    public void An_empty_combat_log_is_an_empty_list_and_an_error_is_null()
    {
        Assert.Empty(CombatLog.Parse("Combat log empty.")!);
        Assert.Null(CombatLog.Parse("invalid player"));
    }

    // ---------------------------------------------------------------- server alerts

    private static ServerInfo Info(int players, double fps, long uptime) => new("Test", players, 100, 0, 0, 1000, fps, uptime, 1000, "Procedural Map");
    private static readonly DateTime T0 = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_restart_is_noticed_when_the_uptime_goes_backwards()
    {
        var e = new AlertEngine();
        var cfg = new AlertConfig();
        Assert.Empty(e.OnReading(T0, Info(20, 60, 50_000), cfg, "Main"));
        Assert.Empty(e.OnReading(T0.AddSeconds(10), Info(20, 60, 50_010), cfg, "Main"));
        var a = Assert.Single(e.OnReading(T0.AddSeconds(20), Info(0, 60, 15), cfg, "Main"));
        Assert.Equal(AlertKind.Restarted, a.Kind);
        Assert.Contains("Main restarted", a.Text);
        Assert.Contains("13h 53m", a.Text);
    }

    [Fact]
    public void A_restart_is_not_announced_when_that_alert_is_off()
    {
        var e = new AlertEngine();
        e.OnReading(T0, Info(20, 60, 50_000), new AlertConfig(Restart: false), "Main");
        Assert.Empty(e.OnReading(T0.AddSeconds(10), Info(0, 60, 5), new AlertConfig(Restart: false), "Main"));
    }

    [Fact]
    public void Low_fps_must_last_two_minutes_and_is_told_once_until_it_recovers()
    {
        var e = new AlertEngine();
        var cfg = new AlertConfig(LowFps: true, FpsBelow: 20);
        Assert.Empty(e.OnReading(T0, Info(10, 12, 1000), cfg, "Main"));
        Assert.Empty(e.OnReading(T0.AddSeconds(100), Info(10, 12, 1100), cfg, "Main"));
        Assert.Equal(AlertKind.LowFps, Assert.Single(e.OnReading(T0.AddSeconds(121), Info(10, 12, 1121), cfg, "Main")).Kind);
        Assert.Empty(e.OnReading(T0.AddSeconds(200), Info(10, 12, 1200), cfg, "Main"));
    }

    [Fact]
    public void A_big_drop_in_players_is_told_but_a_small_one_is_not()
    {
        var e = new AlertEngine();
        var cfg = new AlertConfig(Restart: true, PlayerDrop: true);
        e.OnReading(T0, Info(30, 60, 1000), cfg, "Main");
        Assert.Empty(e.OnReading(T0.AddSeconds(10), Info(27, 60, 1010), cfg, "Main"));
        var a = Assert.Single(e.OnReading(T0.AddSeconds(20), Info(12, 60, 1020), cfg, "Main"));
        Assert.Equal(AlertKind.PlayerDrop, a.Kind);
        Assert.Contains("from 30 to 12", a.Text);
    }

    [Fact]
    public void Players_vanishing_in_a_restart_is_not_also_a_drop()
    {
        var e = new AlertEngine();
        var cfg = new AlertConfig(Restart: true, PlayerDrop: true);
        e.OnReading(T0, Info(30, 60, 1000), cfg, "Main");
        var alerts = e.OnReading(T0.AddSeconds(30), Info(0, 60, 10), cfg, "Main");
        Assert.Equal(AlertKind.Restarted, Assert.Single(alerts).Kind);
    }

    // ---------------------------------------------------------------- F7 reports

    [Fact]
    public void An_f7_report_is_read_and_colour_codes_are_removed()
    {
        var r = PlayerReport.Parse($$"""{"PlayerId":"{{A}}","PlayerName":"Ash","TargetId":"{{B}}","TargetName":"<color=red>Vex</color>","Subject":"aimbot","Message":"through walls","Type":"cheat"}""", T0)!;
        Assert.True(r.AboutPlayer);
        Assert.Equal("Vex", r.TargetName);
        Assert.Equal("cheat", r.TypeLabel);
        Assert.Equal("Ash reported Vex (cheat): aimbot", r.Summary);
    }

    [Fact]
    public void Feedback_has_no_target_and_a_number_type_is_put_in_words()
    {
        var r = PlayerReport.Parse($$"""{"PlayerId":"{{A}}","PlayerName":"Ash","Subject":"stuck","Message":"rock","Type":1}""", T0)!;
        Assert.False(r.AboutPlayer);
        Assert.Equal("bug", r.TypeLabel);
        Assert.Equal("Ash sent bug: stuck", r.Summary);
        Assert.Null(PlayerReport.Parse("""{"Username":"Ash","Message":"hi"}""", T0));
        Assert.Null(PlayerReport.Parse("not json", T0));
    }

    [Fact]
    public void Reports_are_kept_newest_first_and_counted_per_player()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bunker-reports-" + Guid.NewGuid().ToString("N"));
        try
        {
            const string id = "srv1";
            var store = new ReportStore(() => id, dir);
            store.Add(new PlayerReport { TargetId = B, Subject = "first" });
            store.Add(new PlayerReport { TargetId = B, Subject = "second" });
            store.Add(new PlayerReport { TargetId = A, Subject = "third" });
            Assert.Equal("third", store.All[0].Subject);
            Assert.Equal(2, store.CountAbout(B));
            Assert.Equal(3, store.Unread);
            store.MarkRead();
            Assert.Equal(0, store.Unread);
            Assert.Equal(3, new ReportStore(() => id, dir).All.Count); // saved on disk
            store.Clear();
            Assert.Empty(new ReportStore(() => id, dir).All);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    // ---------------------------------------------------------------- Discord

    [Theory]
    [InlineData("https://discord.com/api/webhooks/123456789012345678/abcdefghijklmnopqrstuvwxyz_-ABCDEF", true)]
    [InlineData("https://ptb.discord.com/api/webhooks/123456789012345678/abcdefghijklmnopqrstuvwxyz", true)]
    [InlineData("http://discord.com/api/webhooks/123456789012345678/abcdefghijklmnopqrstuvwxyz", false)]
    [InlineData("https://evil.example/api/webhooks/123456789012345678/abcdefghijklmnopqrstuvwxyz", false)]
    [InlineData("https://discord.com/api/webhooks/123/short", false)]
    public void Only_real_discord_webhook_addresses_are_accepted(string url, bool ok) => Assert.Equal(ok, DiscordWebhook.IsValid(url));

    [Fact]
    public void A_discord_message_switches_mentions_off_so_players_cannot_ping_everyone()
    {
        using var doc = JsonDocument.Parse(DiscordWebhook.Payload("Watch-word in chat", "**Vex**: @everyone free loot", DiscordWebhook.Blue, "Main"));
        var root = doc.RootElement;
        Assert.Equal("Bunker", root.GetProperty("username").GetString());
        Assert.Equal(0, root.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength());
        var embed = root.GetProperty("embeds")[0];
        Assert.Equal("Watch-word in chat", embed.GetProperty("title").GetString());
        Assert.Equal("Main", embed.GetProperty("footer").GetProperty("text").GetString());
        Assert.Equal(DiscordWebhook.Red, DiscordWebhook.ColourFor(AlertKind.Report));
    }

    // ---------------------------------------------------------------- wipes

    private static DateTime Utc(int y, int mo, int d, int h = 0, int mi = 0) => new(y, mo, d, h, mi, 0, DateTimeKind.Utc);

    [Fact]
    public void The_forced_wipe_is_the_first_thursday_at_2pm_us_eastern()
    {
        Assert.Equal(Utc(2027, 1, 7, 19), WipeMath.NextForced(Utc(2026, 12, 20)));
        Assert.Equal(Utc(2027, 7, 1, 18), WipeMath.NextForced(Utc(2027, 6, 15))); // summer time
        Assert.Equal(Utc(2027, 2, 4, 19), WipeMath.NextForced(Utc(2027, 1, 7, 20))); // just after this month's
    }

    [Fact]
    public void Your_own_wipe_repeats_forward_and_the_sooner_of_the_two_is_shown()
    {
        var weekly = new WipePlan { Mode = WipePlan.Custom, CustomUtc = Utc(2026, 12, 3, 19), RepeatDays = 7 };
        Assert.Equal(Utc(2026, 12, 24, 19), WipeMath.NextCustom(weekly, Utc(2026, 12, 20)));
        Assert.Null(WipeMath.NextCustom(new WipePlan { Mode = WipePlan.Custom, CustomUtc = Utc(2026, 12, 3, 19) }, Utc(2026, 12, 20)));
        Assert.Equal((Utc(2026, 12, 24, 19), false), WipeMath.Next(weekly, Utc(2026, 12, 20)));
        Assert.Equal((Utc(2027, 1, 7, 19), true), WipeMath.Next(null, Utc(2026, 12, 20)));
        weekly.Mode = WipePlan.Forced; // a saved date is ignored when only the forced wipe is chosen
        Assert.True(WipeMath.Next(weekly, Utc(2026, 12, 20)).Forced);
    }

    [Fact]
    public void Wipe_warnings_come_once_each_and_only_the_latest_one_due()
    {
        var wipe = Utc(2027, 1, 7, 19);
        Assert.Null(WipeMath.WarningDue(wipe, wipe.AddMinutes(-61), new HashSet<int>()));
        Assert.Equal(60, WipeMath.WarningDue(wipe, wipe.AddMinutes(-59), new HashSet<int>()));
        Assert.Null(WipeMath.WarningDue(wipe, wipe.AddMinutes(-58), new HashSet<int> { 60 }));
        Assert.Equal(10, WipeMath.WarningDue(wipe, wipe.AddMinutes(-8), new HashSet<int>()));
        Assert.Null(WipeMath.WarningDue(wipe, wipe.AddSeconds(1), new HashSet<int>()));
        Assert.Equal("Server wipe in 1 minute!", WipeMath.WarningText(1, false));
        Assert.Equal("Forced wipe in 30 minutes!", WipeMath.WarningText(30, true));
    }

    [Fact]
    public void The_countdown_reads_in_days_hours_or_minutes()
    {
        Assert.Equal("3d 4h", WipeMath.Countdown(TimeSpan.FromMinutes(3 * 1440 + 4 * 60 + 5)));
        Assert.Equal("5h 20m", WipeMath.Countdown(TimeSpan.FromMinutes(320)));
        Assert.Equal("12m", WipeMath.Countdown(TimeSpan.FromMinutes(12)));
        Assert.Equal("0m", WipeMath.Countdown(TimeSpan.FromMinutes(-5)));
    }

    // ---------------------------------------------------------------- backups

    private static AppSettings Sample()
    {
        var s = new AppSettings();
        var server = new ServerProfile { Id = "srv1", Name = "Main", Host = "1.2.3.4", Port = 28016, PasswordProtected = "secret-blob" };
        s.Servers.Add(server);
        s.ActiveServerId = "srv1";
        s.SteamApiKeyProtected = "steam-blob";
        s.DiscordWebhookProtected = "discord-blob";
        s.DiscordEnabled = true;
        s.Shortcuts.Add(new CommandShortcut { Label = "Save", Command = "server.save" });
        s.WatchList.Add(new WatchEntry { SteamId = A, Name = "Vex" });
        s.GiveKits.Add(new GiveKit { Name = "Starter", Items = { new KitItem { Item = "wood", Amount = 1000 } } });
        s.WipePlans["srv1"] = new WipePlan { Mode = WipePlan.Custom, CustomUtc = Utc(2027, 1, 1, 19), RepeatDays = 7, WarnPlayers = true };
        return s;
    }

    [Fact]
    public void A_backup_never_contains_passwords_keys_or_the_webhook()
    {
        var s = Sample();
        var text = Backup.Write(s, new() { ["srv1"] = new() { new PlayerRecord { SteamId = A, Name = "Vex", Note = "watch him" } } }, T0);
        Assert.DoesNotContain("secret-blob", text);
        Assert.DoesNotContain("steam-blob", text);
        Assert.DoesNotContain("discord-blob", text);
        Assert.Equal("secret-blob", s.Servers[0].PasswordProtected); // the settings in use are untouched

        var b = Backup.Read(text)!;
        Assert.Equal("Main", b.Settings.Servers[0].Name);
        Assert.Equal(7, b.Settings.WipePlans["srv1"].RepeatDays);
        Assert.Equal("watch him", b.Players["srv1"][0].Note);
        Assert.Contains("1 server, 1 shortcut, 0 schedules, 1 watched player, 1 kit", Backup.Describe(b));
        Assert.Null(Backup.Read("""{"Servers":[]}""")); // other JSON is not a backup
        Assert.Null(Backup.Read("nonsense"));
    }

    [Fact]
    public void Restoring_keeps_this_pcs_passwords_and_secrets()
    {
        var here = Sample();
        var backup = Backup.Read(Backup.Write(Sample(), new(), T0))!.Settings;
        backup.Servers.Add(new ServerProfile { Id = "srv2", Name = "New one", Host = "5.6.7.8" });
        backup.Shortcuts.Add(new CommandShortcut { Label = "Time", Command = "env.time 12" });
        var restored = Backup.Restore(here, backup);
        Assert.Equal("secret-blob", restored.Servers.Single(s => s.Id == "srv1").PasswordProtected);
        Assert.Null(restored.Servers.Single(s => s.Id == "srv2").PasswordProtected);
        Assert.Equal(new[] { "New one" }, Backup.NeedPassword(restored).Select(s => s.Name));
        Assert.Equal("steam-blob", restored.SteamApiKeyProtected);
        Assert.Equal("discord-blob", restored.DiscordWebhookProtected);
        Assert.Equal(2, restored.Shortcuts.Count);
    }

    [Fact]
    public void Copying_restored_settings_onto_the_ones_in_use_copies_every_saved_value()
    {
        var live = new AppSettings();
        var from = Sample();
        SettingsPage.CopySettings(from, live);
        Assert.Equal(JsonSerializer.Serialize(from), JsonSerializer.Serialize(live));
    }
}
