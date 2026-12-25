namespace Bunker;

/// <summary>
/// When a server wipes. Every Rust server wipes on Facepunch's forced wipe (the first Thursday of each month, at the monthly update). Many also
/// wipe on their own schedule, such as every week. Bunker only counts down and warns players; the wipe itself is done by the server host.
/// </summary>
public class WipePlan
{
    public const string Forced = "forced", Custom = "custom";

    /// <summary>Forced: only the monthly forced wipe. Custom: your own date too (whichever is sooner).</summary>
    public string Mode { get; set; } = Forced;
    /// <summary>Your next wipe, for Custom.</summary>
    public DateTime? CustomUtc { get; set; }
    /// <summary>Repeat your wipe every this many days (7 = weekly, 14 = every two weeks), or 0 for once.</summary>
    public int RepeatDays { get; set; }
    /// <summary>Warn players in chat 60, 30, 10, 5 and 1 minutes before. Needs Bunker connected.</summary>
    public bool WarnPlayers { get; set; }
}

/// <summary>The wipe dates and warnings. The same rules as the Android app.</summary>
public static class WipeMath
{
    public static readonly int[] WarnMinutes = { 60, 30, 10, 5, 1 };

    private static TimeZoneInfo Eastern()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time"); }
        catch { return TimeZoneInfo.Utc; }
    }

    /// <summary>The next forced wipe after now: the first Thursday of the month at 2pm US Eastern (when Facepunch releases the update).</summary>
    public static DateTime NextForced(DateTime nowUtc)
    {
        var zone = Eastern();
        DateTime ForcedIn(int year, int month)
        {
            var d = new DateTime(year, month, 1);
            while (d.DayOfWeek != DayOfWeek.Thursday) d = d.AddDays(1);
            return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(d.AddHours(14), DateTimeKind.Unspecified), zone);
        }
        var local = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone);
        var thisMonth = ForcedIn(local.Year, local.Month);
        if (thisMonth > nowUtc) return thisMonth;
        var next = new DateTime(local.Year, local.Month, 1).AddMonths(1);
        return ForcedIn(next.Year, next.Month);
    }

    /// <summary>Your own next wipe, rolled forward by the repeat. Null if it was a one-off that has passed, or none is set.</summary>
    public static DateTime? NextCustom(WipePlan plan, DateTime nowUtc)
    {
        if (plan.CustomUtc is not { } first) return null;
        if (first > nowUtc) return first;
        if (plan.RepeatDays <= 0) return null;
        var step = TimeSpan.FromDays(plan.RepeatDays);
        var periods = (long)((nowUtc - first).Ticks / step.Ticks) + 1;
        return first + TimeSpan.FromTicks(step.Ticks * periods);
    }

    /// <summary>The next wipe for a plan, and whether it is the forced one.</summary>
    public static (DateTime When, bool Forced) Next(WipePlan? plan, DateTime nowUtc)
    {
        var forced = NextForced(nowUtc);
        var custom = plan?.Mode == WipePlan.Custom ? NextCustom(plan, nowUtc) : null;
        return custom is { } c && c < forced ? (c, false) : (forced, true);
    }

    /// <summary>
    /// Which warning to send now, if any: the smallest of WarnMinutes whose time has come and that was not sent yet for this wipe. Sending only the
    /// smallest means connecting 8 minutes before a wipe sends "10 minutes" once, not 60, 30 and 10 together.
    /// </summary>
    public static int? WarningDue(DateTime wipeUtc, DateTime nowUtc, ISet<int> alreadySent)
    {
        var left = wipeUtc - nowUtc;
        if (left <= TimeSpan.Zero) return null;
        var reached = WarnMinutes.Where(m => left <= TimeSpan.FromMinutes(m)).ToList();
        if (reached.Count == 0) return null;
        var m = reached.Min();
        return alreadySent.Contains(m) ? null : m;
    }

    public static string WarningText(int minutes, bool forced) =>
        $"{(forced ? "Forced wipe" : "Server wipe")} in {minutes} minute{(minutes == 1 ? "" : "s")}!";

    /// <summary>"3d 4h", "5h 20m", "12m", for the countdown.</summary>
    public static string Countdown(TimeSpan left)
    {
        var m = Math.Max(0, (long)left.TotalMinutes);
        long d = m / 1440, h = m % 1440 / 60, min = m % 60;
        return d > 0 ? $"{d}d {h}h" : h > 0 ? $"{h}h {min}m" : $"{min}m";
    }
}

/// <summary>Warns players in chat before a wipe, if that is switched on for the active server.</summary>
public sealed class WipeWarner : IDisposable
{
    private readonly Core _core;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15_000 };
    private DateTime _warnedFor;
    private readonly HashSet<int> _warned = new();

    public WipeWarner(Core core)
    {
        _core = core;
        _timer.Tick += async (_, _) => await CheckAsync();
        _timer.Start();
    }

    private async Task CheckAsync()
    {
        if (_core.State != ConnState.Connected || _core.Settings.ActiveServer is not { } server) return;
        if (!_core.Settings.WipePlans.TryGetValue(server.Id, out var plan) || !plan.WarnPlayers) return;
        var now = DateTime.UtcNow;
        var (wipe, forced) = WipeMath.Next(plan, now);
        if (wipe != _warnedFor) { _warnedFor = wipe; _warned.Clear(); }
        if (WipeMath.WarningDue(wipe, now, _warned) is not { } m) return;
        foreach (var w in WipeMath.WarnMinutes.Where(w => w >= m)) _warned.Add(w);
        var left = (int)Math.Ceiling((wipe - now).TotalMinutes);
        await _core.SendCommandAsync("say " + Cmd.Quote(WipeMath.WarningText(left, forced)));
    }

    public void Dispose() => _timer.Dispose();
}
