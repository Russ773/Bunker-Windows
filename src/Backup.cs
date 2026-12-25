using System.Text.Json;

namespace Bunker;

/// <summary>A Bunker backup: everything you set up, to move to another PC or keep safe.</summary>
public class BackupFile
{
    public const string Marker = "Bunker RCON backup";

    /// <summary>Must say Marker, so any other JSON file is not taken for a backup.</summary>
    public string App { get; set; } = "";
    public int Version { get; set; } = 1;
    public DateTime CreatedUtc { get; set; }
    public AppSettings Settings { get; set; } = new();
    /// <summary>Player databases (with your notes), by server id.</summary>
    public Dictionary<string, List<PlayerRecord>> Players { get; set; } = new();
}

/// <summary>
/// Writing and reading backups. RCON passwords, the Steam key and the Discord webhook are NOT in the file: they are encrypted for this Windows
/// user only, and a backup file can end up anywhere, so they are left out on purpose. After restoring, each server asks for its password once.
/// </summary>
public static class Backup
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static string Write(AppSettings settings, Dictionary<string, List<PlayerRecord>> players, DateTime nowUtc)
    {
        // A copy through JSON, so blanking the secrets cannot touch the settings in use.
        var clean = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
        foreach (var s in clean.Servers) s.PasswordProtected = null;
        clean.SteamApiKeyProtected = null;
        clean.DiscordWebhookProtected = null;
        clean.DiscordEnabled = false;
        return JsonSerializer.Serialize(new BackupFile { App = BackupFile.Marker, CreatedUtc = nowUtc, Settings = clean, Players = players }, Indented);
    }

    public static BackupFile? Read(string text)
    {
        try
        {
            var b = JsonSerializer.Deserialize<BackupFile>(text);
            return b is not null && b.App == BackupFile.Marker && b.Version >= 1 ? b : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// The settings after restoring a backup over the current ones. Everything comes from the backup, except the secrets: a server with the same id
    /// keeps its password, and the Steam key and Discord webhook stay as they are on this PC. Window and startup choices stay too (they belong to this PC).
    /// </summary>
    public static AppSettings Restore(AppSettings current, AppSettings backup)
    {
        var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(backup))!;
        var keep = current.Servers.ToDictionary(s => s.Id, s => s.PasswordProtected);
        foreach (var s in restored.Servers) s.PasswordProtected = keep.GetValueOrDefault(s.Id);
        if (restored.ActiveServerId is null || restored.Servers.All(s => s.Id != restored.ActiveServerId)) restored.ActiveServerId = restored.Servers.FirstOrDefault()?.Id;
        restored.SteamApiKeyProtected = current.SteamApiKeyProtected;
        restored.DiscordWebhookProtected = current.DiscordWebhookProtected;
        restored.DiscordEnabled = backup.DiscordEnabled && !string.IsNullOrEmpty(current.DiscordWebhookProtected);
        restored.StartHiddenAtLogin = current.StartHiddenAtLogin;
        restored.StartMaximised = current.StartMaximised;
        restored.LastSeenVersion = current.LastSeenVersion;
        return restored;
    }

    /// <summary>Servers that will need their password typed again after a restore.</summary>
    public static List<ServerProfile> NeedPassword(AppSettings restored) => restored.Servers.Where(s => string.IsNullOrEmpty(s.PasswordProtected)).ToList();

    /// <summary>A short description of what a backup holds, for the confirm box.</summary>
    public static string Describe(BackupFile b)
    {
        var s = b.Settings;
        static string N(int count, string one, string? many = null) => $"{count:N0} {(count == 1 ? one : many ?? one + "s")}";
        var notes = b.Players.Values.Sum(l => l.Count(p => !string.IsNullOrWhiteSpace(p.Note)));
        return string.Join(", ", new[]
        {
            N(s.Servers.Count, "server"), N(s.Shortcuts.Count, "shortcut"), N(s.Schedules.Count, "schedule"), N(s.WatchList.Count, "watched player"),
            N(s.GiveKits.Count, "kit"), N(s.SavedAnnouncements.Count, "saved message"),
            N(b.Players.Values.Sum(l => l.Count), "player in the database", "players in the database"), N(notes, "note"),
        });
    }

    /// <summary>The player database files on this PC, by server id.</summary>
    public static Dictionary<string, List<PlayerRecord>> ReadPlayerFiles()
    {
        var all = new Dictionary<string, List<PlayerRecord>>();
        var dir = Path.Combine(AppSettings.Folder, "players");
        if (!Directory.Exists(dir)) return all;
        foreach (var f in Directory.GetFiles(dir, "*.json"))
            try { all[Path.GetFileNameWithoutExtension(f)] = JsonSerializer.Deserialize<List<PlayerRecord>>(File.ReadAllText(f)) ?? new(); } catch { }
        return all;
    }

    /// <summary>Writes the player databases from a backup. A database already on this PC is merged: notes from the backup fill in empty ones.</summary>
    public static void WritePlayerFiles(Dictionary<string, List<PlayerRecord>> players)
    {
        var dir = Path.Combine(AppSettings.Folder, "players");
        Directory.CreateDirectory(dir);
        var existing = ReadPlayerFiles();
        foreach (var (id, list) in players)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(id, "^[A-Za-z0-9_-]{1,64}$")) continue; // the file name comes from the backup
            var merged = existing.GetValueOrDefault(id, new()).ToDictionary(p => p.SteamId);
            foreach (var p in list.Where(p => !string.IsNullOrEmpty(p.SteamId)))
            {
                if (!merged.TryGetValue(p.SteamId, out var mine)) { merged[p.SteamId] = p; continue; }
                if (string.IsNullOrWhiteSpace(mine.Note)) mine.Note = p.Note;
                if (p.FirstSeenUtc != default && (mine.FirstSeenUtc == default || p.FirstSeenUtc < mine.FirstSeenUtc)) mine.FirstSeenUtc = p.FirstSeenUtc;
                if (p.LastSeenUtc > mine.LastSeenUtc) mine.LastSeenUtc = p.LastSeenUtc;
                mine.TotalSeconds = Math.Max(mine.TotalSeconds, p.TotalSeconds);
                mine.Sessions = Math.Max(mine.Sessions, p.Sessions);
            }
            File.WriteAllText(Path.Combine(dir, id + ".json"), JsonSerializer.Serialize(merged.Values.OrderBy(r => r.Name).ToList(), Indented));
        }
    }
}
