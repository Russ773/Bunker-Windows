using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace Bunker;

public enum AlertKind { Restarted, LowFps, PlayerDrop, WatchedJoined, Report, PlayerJoined, ChatWatch }

/// <summary>Something worth a tap on the shoulder: shown as a Windows notification, written in the console, and posted to Discord if set up.</summary>
public sealed record Alert(AlertKind Kind, string Title, string Text);

/// <summary>Which server alerts are switched on, read from Settings each time a reading arrives.</summary>
public sealed record AlertConfig(bool Restart = true, bool LowFps = false, int FpsBelow = 20, int FpsMinutes = 2, bool PlayerDrop = false);

/// <summary>
/// Watches the readings the monitor takes and decides when something is worth an alert: the server restarted, FPS has stayed low,
/// or a lot of players left at once. It only decides; showing it is someone else's job. All times are passed in so it can be tested.
/// The same rules as the Android app.
/// </summary>
public sealed class AlertEngine
{
    public const long RestartSlackSeconds = 30;
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan DropWindow = TimeSpan.FromMinutes(3);
    public const int DropMinPeak = 10, DropMinLost = 5, FpsRecoveryMargin = 3;

    private long? _lastUptime;
    private DateTime? _lowSince;
    private bool _lowFired;
    private DateTime _lastLowFpsAt = DateTime.MinValue;
    private readonly List<(DateTime Time, int Players)> _recent = new();
    private DateTime _lastDropAt = DateTime.MinValue;

    public List<Alert> OnReading(DateTime now, ServerInfo info, AlertConfig cfg, string server)
    {
        var alerts = new List<Alert>();

        // Restart: the uptime went backwards. The last uptime is kept across a reconnect, so a restart Bunker missed while reconnecting still counts.
        var previous = _lastUptime;
        _lastUptime = info.UptimeSeconds;
        if (previous is { } before && info.UptimeSeconds + RestartSlackSeconds < before)
        {
            if (cfg.Restart) alerts.Add(new Alert(AlertKind.Restarted, "Server restarted", $"{server} restarted. It had been up for {PlayersView.Duration(before)}."));
            _lowSince = null; _lowFired = false;
            _recent.Clear();
            _lastDropAt = now; // players always vanish in a restart: that is not a separate alert
        }

        if (cfg.LowFps)
        {
            if (info.Fps < cfg.FpsBelow)
            {
                _lowSince ??= now;
                if (!_lowFired && now - _lowSince.Value >= TimeSpan.FromMinutes(cfg.FpsMinutes) && now - _lastLowFpsAt >= Cooldown)
                {
                    _lowFired = true;
                    _lastLowFpsAt = now;
                    alerts.Add(new Alert(AlertKind.LowFps, "Server FPS is low", $"{server} is at {(int)info.Fps} FPS and has been low for {cfg.FpsMinutes} minutes or more."));
                }
            }
            else if (info.Fps >= cfg.FpsBelow + FpsRecoveryMargin) { _lowSince = null; _lowFired = false; }
        }
        else { _lowSince = null; _lowFired = false; }

        // A sudden drop in players, compared with the busiest moment in the last few minutes.
        _recent.Add((now, info.Players));
        _recent.RemoveAll(r => now - r.Time > DropWindow);
        if (cfg.PlayerDrop)
        {
            var peak = _recent.Count > 0 ? _recent.Max(r => r.Players) : info.Players;
            if (peak >= DropMinPeak && info.Players <= peak * 0.6 && peak - info.Players >= DropMinLost && now - _lastDropAt >= Cooldown)
            {
                _lastDropAt = now;
                alerts.Add(new Alert(AlertKind.PlayerDrop, "Players dropped", $"{server} went from {peak} to {info.Players} players in the last few minutes."));
            }
        }
        return alerts;
    }

    /// <summary>Another server was chosen: its uptime has nothing to do with the last one's.</summary>
    public void Reset() { _lastUptime = null; _lowSince = null; _lowFired = false; _recent.Clear(); }
}

/// <summary>A player on the watch list. The name is only for showing; the Steam ID is what is matched.</summary>
public class WatchEntry
{
    public string SteamId { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime AddedUtc { get; set; }
}

/// <summary>An F7 report from a player. TargetId is empty for feedback (bugs, ideas), which is about no one.</summary>
public class PlayerReport
{
    public DateTime Time { get; set; }
    public string ReporterId { get; set; } = "";
    public string ReporterName { get; set; } = "";
    public string TargetId { get; set; } = "";
    public string TargetName { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Message { get; set; } = "";
    public string Type { get; set; } = "";

    public bool AboutPlayer => TargetId.Trim().Length > 0;

    /// <summary>The report type in words: cheat, abuse, name, spam and so on, or "feedback" for reports about no player.</summary>
    public string TypeLabel => Type.Trim().Length == 0 ? (AboutPlayer ? "report" : "feedback")
        : Type.All(char.IsDigit) ? (int.TryParse(Type, out var n) && n is >= 0 and < 6 ? new[] { "general", "bug", "cheat", "abuse", "idea", "other" }[n] : "report")
        : Type;

    /// <summary>"Ash reported Vex (cheat): aimbot at oil rig".</summary>
    public string Summary => AboutPlayer
        ? $"{Or(ReporterName, ReporterId)} reported {Or(TargetName, TargetId)} ({TypeLabel}): {Subject}"
        : $"{Or(ReporterName, ReporterId)} sent {TypeLabel}: {Subject}";

    private static string Or(string a, string b) => string.IsNullOrWhiteSpace(a) ? b : a;

    /// <summary>
    /// The server sends every F7 report to RCON as a "Report" message whose text is JSON: PlayerId, PlayerName (who reported), TargetId,
    /// TargetName (who was reported), Subject, Message and Type. Returns null if the text is not a report.
    /// </summary>
    public static PlayerReport? Parse(string raw, DateTime now)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("PlayerId", out _) || !r.TryGetProperty("Subject", out _)) return null;
            string S(string name) => r.TryGetProperty(name, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ValueKind is JsonValueKind.Null ? "" : v.GetRawText()) : "";
            string Clip(string s, int max) => s.Length <= max ? s : s[..max];
            return new PlayerReport
            {
                Time = now,
                ReporterId = S("PlayerId"),
                ReporterName = ChatText.StripMarkup(S("PlayerName")),
                TargetId = S("TargetId"),
                TargetName = ChatText.StripMarkup(S("TargetName")),
                Subject = Clip(ChatText.StripMarkup(S("Subject")), 200),
                Message = Clip(ChatText.StripMarkup(S("Message")), 2000),
                Type = S("Type").ToLowerInvariant(),
            };
        }
        catch { return null; }
    }
}

/// <summary>F7 reports for the active server, newest first, saved on this PC (the last 300). Unread counts reports since the list was last looked at.</summary>
public sealed class ReportStore
{
    public const int Max = 300;
    private readonly Func<string?> _serverId;
    private readonly string _folder;
    private List<PlayerReport> _reports = new();
    private string? _loadedFor;

    public event Action? Changed;
    public int Unread { get; private set; }

    /// <param name="folder">Where the files go; Bunker's data folder unless a test says otherwise.</param>
    public ReportStore(Func<string?> serverId, string? folder = null)
    {
        _serverId = serverId;
        _folder = folder ?? Path.Combine(AppSettings.Folder, "reports");
        Reload();
    }

    public IReadOnlyList<PlayerReport> All { get { EnsureLoaded(); return _reports; } }

    private string? FilePath() => _serverId() is { } id ? Path.Combine(_folder, id + ".json") : null;

    private void EnsureLoaded() { if (_loadedFor != _serverId()) Reload(); }

    public void Reload()
    {
        _loadedFor = _serverId();
        Unread = 0;
        try { _reports = FilePath() is { } p && File.Exists(p) ? JsonSerializer.Deserialize<List<PlayerReport>>(File.ReadAllText(p)) ?? new() : new(); }
        catch { _reports = new(); }
        Changed?.Invoke();
    }

    private void Save()
    {
        try
        {
            if (FilePath() is not { } p) return;
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, JsonSerializer.Serialize(_reports));
        }
        catch { }
    }

    public void Add(PlayerReport report)
    {
        EnsureLoaded();
        _reports.Insert(0, report);
        if (_reports.Count > Max) _reports.RemoveRange(Max, _reports.Count - Max);
        Unread++;
        Save();
        Changed?.Invoke();
    }

    public void MarkRead() { if (Unread == 0) return; Unread = 0; Changed?.Invoke(); }

    public void Clear() { _reports.Clear(); Unread = 0; Save(); Changed?.Invoke(); }

    /// <summary>How many reports name this player as the one reported.</summary>
    public int CountAbout(string steamId) { EnsureLoaded(); return _reports.Count(r => r.TargetId == steamId); }
}

/// <summary>Discord webhook messages: building them and checking an address. No network here, so it can be tested.</summary>
public static class DiscordWebhook
{
    private static readonly Regex Url = new(@"^https://(?:(?:ptb|canary)\.)?discord(?:app)?\.com/api/webhooks/\d{5,30}/[A-Za-z0-9_-]{20,200}$");

    public const int Red = 0xE5484D, Orange = 0xF5A524, Blue = 0x3E9BFF;

    public static bool IsValid(string? url) => url is not null && Url.IsMatch(url.Trim());

    /// <summary>
    /// The JSON for one alert: an embed with a title, text and colour. Mentions are switched off (allowed_mentions with nothing in it),
    /// so a player typing @everyone in chat can never ping the admins' Discord.
    /// </summary>
    public static string Payload(string title, string text, int colour, string server)
    {
        static string Clip(string s, int max) => s.Length <= max ? s : s[..max];
        var o = new JsonObject
        {
            ["username"] = "Bunker",
            ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() },
            ["embeds"] = new JsonArray(new JsonObject
            {
                ["title"] = Clip(title, 250),
                ["description"] = Clip(text, 3500),
                ["color"] = colour,
                ["footer"] = new JsonObject { ["text"] = Clip(server, 200) },
            }),
        };
        return o.ToJsonString();
    }

    public static int ColourFor(AlertKind kind) => kind switch
    {
        AlertKind.Restarted or AlertKind.Report => Red,
        AlertKind.LowFps or AlertKind.PlayerDrop => Orange,
        _ => Blue,
    };
}

/// <summary>
/// Sends alerts to the Discord channel the admin chose, so a whole admin team sees them. Off unless a webhook is set. Messages go one at a time,
/// at most one every two seconds (Discord limits webhooks), and if a burst piles up the oldest extra ones are dropped rather than flooding the channel.
/// </summary>
public sealed class DiscordAlerts
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly Func<string?> _webhook;
    private readonly Channel<string> _queue = Channel.CreateBounded<string>(new BoundedChannelOptions(10) { FullMode = BoundedChannelFullMode.DropOldest });

    public DiscordAlerts(Func<string?> webhook)
    {
        _webhook = webhook;
        _ = Task.Run(SendLoopAsync);
    }

    private async Task SendLoopAsync()
    {
        await foreach (var body in _queue.Reader.ReadAllAsync())
        {
            if (_webhook() is not { } url) continue;
            await PostAsync(url, body);
            await Task.Delay(2000);
        }
    }

    public bool Enabled => _webhook() is not null;

    public void Send(Alert alert, string server)
    {
        if (!Enabled) return;
        _queue.Writer.TryWrite(DiscordWebhook.Payload(alert.Title, alert.Text, DiscordWebhook.ColourFor(alert.Kind), server));
    }

    /// <summary>Sends a test message. Returns null when it worked, or what went wrong.</summary>
    public static async Task<string?> TestAsync(string url)
    {
        if (!DiscordWebhook.IsValid(url)) return "That is not a Discord webhook address. It starts with https://discord.com/api/webhooks/";
        return await PostAsync(url.Trim(), DiscordWebhook.Payload("Bunker is connected", "Alerts from Bunker will appear in this channel.", DiscordWebhook.Blue, "Test message"));
    }

    private static async Task<string?> PostAsync(string url, string body)
    {
        try
        {
            using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            using var r = await Http.PostAsync(url + "?wait=true", content);
            return r.IsSuccessStatusCode ? null : $"Discord said {(int)r.StatusCode}" + ((int)r.StatusCode == 404 ? " (the webhook was deleted)" : "");
        }
        catch (Exception e) { return "Could not reach Discord: " + e.Message; }
    }
}

/// <summary>
/// Puts the alerts together: server readings, joins (watch list and, if wanted, everyone), F7 reports and chat watch-words. Each alert is written
/// in the console, raised for the tray to show, and posted to Discord when that is set up.
/// </summary>
public sealed class AlertCenter
{
    private readonly Core _core;
    private readonly AlertEngine _engine = new();
    public DiscordAlerts Discord { get; }

    /// <summary>Raised on the UI thread for every alert; the tray shows it as a notification.</summary>
    public event Action<Alert>? Raised;

    public AlertCenter(Core core)
    {
        _core = core;
        Discord = new DiscordAlerts(() =>
        {
            var s = _core.Settings;
            if (!s.DiscordEnabled) return null;
            var url = Secret.Unprotect(s.DiscordWebhookProtected);
            return DiscordWebhook.IsValid(url) ? url : null;
        });
        _core.Monitor.Updated += OnReading;
        _core.ServerChanged += _engine.Reset;
        _core.Tracker.ActivityAdded += OnActivity;
        _core.Log.Added += OnLog;
    }

    private string Server => _core.Settings.ActiveServer?.DisplayName ?? "The server";

    private void OnReading()
    {
        if (_core.State != ConnState.Connected || _core.Monitor.Info is not { } info) return;
        var s = _core.Settings;
        foreach (var a in _engine.OnReading(DateTime.UtcNow, info, new AlertConfig(s.AlertRestart, s.AlertLowFps, Math.Clamp(s.AlertFpsBelow, 1, 500), 2, s.AlertPlayerDrop), Server))
            Raise(a);
    }

    private void OnActivity(ActivityEvent e)
    {
        if (!e.Joined) return;
        var s = _core.Settings;
        var watched = s.WatchList.FirstOrDefault(w => w.SteamId == e.SteamId);
        if (watched is not null && s.AlertWatchList)
        {
            var note = _core.Tracker.Records.FirstOrDefault(r => r.SteamId == e.SteamId)?.Note ?? "";
            var name = string.IsNullOrWhiteSpace(e.Name) ? (watched.Name.Length > 0 ? watched.Name : e.SteamId) : e.Name;
            Raise(new Alert(AlertKind.WatchedJoined, "Watched player joined", $"{name} joined {Server}." + (note.Length > 0 ? "\nYour note: " + note : "")));
        }
        else if (s.NotifyJoins)
            Raise(new Alert(AlertKind.PlayerJoined, "Player joined", $"{(string.IsNullOrWhiteSpace(e.Name) ? e.SteamId : e.Name)} joined {Server}."), log: false);
    }

    private void OnLog(LogEntry e)
    {
        // Chat watch-words already show a notification (see TrayService); this only copies them to Discord when asked.
        if (e.Kind != LogKind.Chat || !_core.Settings.DiscordChatWatch || !WatchWords.Matches(_core.Settings.ChatWatchWords, e.Text)) return;
        Discord.Send(new Alert(AlertKind.ChatWatch, "Watch-word in chat", $"**{e.UserName ?? "?"}**: {e.Message ?? e.Text}"), Server);
    }

    /// <summary>A player pressed F7. Called by Core when a "Report" message arrives.</summary>
    public void OnReport(PlayerReport r)
    {
        _core.Reports.Add(r);
        if (r.AboutPlayer && _core.Settings.AlertReports)
            Raise(new Alert(AlertKind.Report, "Player report on " + Server, r.Summary + (r.Message.Length > 0 ? "\n" + (r.Message.Length > 300 ? r.Message[..300] : r.Message) : "")), log: false);
    }

    private void Raise(Alert a, bool log = true)
    {
        if (log) _core.Log.Add($"{a.Title}: {a.Text.Replace("\n", "  ")}", LogKind.Warning);
        Raised?.Invoke(a);
        Discord.Send(a, Server);
    }
}
