using System.Text.RegularExpressions;

namespace Bunker;

/// <summary>Ban lengths: for good, or for a day up to 30 days. The server lifts a timed ban by itself.</summary>
public static class BanLength
{
    public sealed record Option(string Label, int? Days); // Days null = permanent

    public static readonly Option[] Options =
    {
        new("Permanent", null), new("1 day", 1), new("3 days", 3), new("1 week", 7), new("2 weeks", 14), new("30 days", 30),
    };

    /// <summary>The banid command for a player, with an optional length in days. Name and reason are quoted safely.</summary>
    public static string Command(string steamId, string name, string reason, int? days)
    {
        var line = $"banid {steamId} {Cmd.Quote(string.IsNullOrWhiteSpace(name) ? steamId : name)} {Cmd.Quote(string.IsNullOrWhiteSpace(reason) ? "Banned by admin" : reason)}";
        return days is > 0 ? $"{line} {days}d" : line;
    }

    public static string Describe(int? days) => days switch
    {
        null => "This bans the player permanently.",
        1 => "This bans the player for 1 day.",
        _ => $"This bans the player for {days} days.",
    };
}

/// <summary>Commands that give or take away a player's admin rights. The server config is saved afterwards so they last.</summary>
public static class AdminRights
{
    public sealed record Change(string Label, string Verb, bool Grants, bool Dangerous = false);

    public static readonly Change[] Changes =
    {
        new("Make moderator", "moderatorid", true),
        new("Remove moderator", "removemoderator", false),
        new("Make owner (full admin)", "ownerid", true, Dangerous: true),
        new("Remove owner", "removeowner", false),
    };

    public static string Command(Change change, string steamId, string name) =>
        change.Grants ? $"{change.Verb} {steamId} {Cmd.Quote(string.IsNullOrWhiteSpace(name) ? steamId : name)} \"Bunker\"" : $"{change.Verb} {steamId}";
}

/// <summary>Commands for doing one thing to several players at once. Anything that is not a Steam ID is left out, and each player appears once.</summary>
public static class GroupAction
{
    private static readonly Regex SteamId = new(@"^\d{5,20}$");

    private static IEnumerable<string> Clean(IEnumerable<string> ids) => ids.Where(id => SteamId.IsMatch(id)).Distinct();

    public static List<string> Kick(IEnumerable<string> ids, string reason) =>
        Clean(ids).Select(id => $"kick \"{id}\" {Cmd.Quote(string.IsNullOrWhiteSpace(reason) ? "Kicked by admin" : reason)}").ToList();

    public static List<string> Mute(IEnumerable<string> ids, bool mute) =>
        Clean(ids).Select(id => $"{(mute ? "mute" : "unmute")} \"{id}\"").ToList();

    /// <summary>Teleports everyone chosen to one player (the player themselves is skipped).</summary>
    public static List<string> TeleportTo(IEnumerable<string> ids, string targetId) =>
        SteamId.IsMatch(targetId) ? Clean(ids).Where(id => id != targetId).Select(id => $"teleport \"{id}\" \"{targetId}\"").ToList() : new();
}

/// <summary>
/// Reads the reply to <c>combatlog &lt;steamid&gt;</c>: a text table with a header row (time, attacker, id, target, id, weapon, ammo, area,
/// distance, old_hp, new_hp, info...) and one row per hit, columns padded with spaces. Columns are cut where each header word starts.
/// Returns null if the reply is not a combat log (for example "invalid player"), and an empty list for "Combat log empty.".
/// </summary>
public static class CombatLog
{
    public sealed record Hit(double? SecondsAgo, string Attacker, string AttackerId, string Target, string TargetId, string Weapon, string Ammo,
        string Area, string Distance, string OldHp, string NewHp, string Info)
    {
        public bool Headshot => Area.Contains("head", StringComparison.OrdinalIgnoreCase);
    }

    public static List<Hit>? Parse(string text)
    {
        var lines = text.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
        if (lines.Any(l => l.Trim().StartsWith("Combat log empty", StringComparison.OrdinalIgnoreCase))) return new();
        var headerAt = lines.FindIndex(l => { var t = l.TrimStart(); return t.StartsWith("time") && t.Contains("attacker") && t.Contains("target"); });
        if (headerAt < 0) return null;

        var header = lines[headerAt];
        var names = new List<string>();
        var starts = new List<int>();
        foreach (Match m in Regex.Matches(header, @"\S+")) { names.Add(m.Value.ToLowerInvariant()); starts.Add(m.Index); }

        string Col(string row, int i)
        {
            if (i < 0 || i >= starts.Count || starts[i] >= row.Length) return "";
            var end = i + 1 < starts.Count ? Math.Min(starts[i + 1], row.Length) : row.Length;
            return row[starts[i]..end].Trim();
        }
        int Idx(string name, int nth = 0) =>
            names.Select((n, i) => (n, i)).Where(x => x.n == name).Select(x => x.i).Skip(nth).DefaultIfEmpty(-1).First();

        var hits = new List<Hit>();
        foreach (var row in lines.Skip(headerAt + 1))
        {
            var t = row.Trim();
            if (t.StartsWith('+') || t.All(c => c is '-' or ' ')) continue;
            if (t.Contains("events hidden", StringComparison.OrdinalIgnoreCase) || t.Contains("combatlogdelay", StringComparison.OrdinalIgnoreCase)) continue;
            var time = Col(row, Idx("time")).TrimEnd('s');
            hits.Add(new Hit(
                double.TryParse(time, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : null,
                Col(row, Idx("attacker")), Col(row, Idx("id", 0)), Col(row, Idx("target")), Col(row, Idx("id", 1)),
                Col(row, Idx("weapon")), Col(row, Idx("ammo")), Col(row, Idx("area")), Col(row, Idx("distance")),
                Col(row, Idx("old_hp")), Col(row, Idx("new_hp")), Col(row, Idx("info"))));
        }
        return hits;
    }
}
