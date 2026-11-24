namespace Bunker;

/// <summary>
/// Stops one error repeating hundreds of times a second from drowning the console. Each distinct line is shown a few times in every
/// window of time; the rest are counted and reported in a single line when the window ends, so a server stuck in an error loop
/// leaves Bunker usable and the console readable.
/// </summary>
public sealed class FloodGuard
{
    private sealed class Seen { public DateTime Start; public int Shown; public int Hidden; }

    private readonly Dictionary<string, Seen> _seen = new();
    private readonly int _allow;
    private readonly TimeSpan _window;

    public FloodGuard(int allowPerWindow = 3, TimeSpan? window = null)
    {
        _allow = allowPerWindow;
        _window = window ?? TimeSpan.FromSeconds(1);
    }

    /// <summary>True if this line should be shown; false if it is one repeat too many (it is counted instead).</summary>
    public bool Allow(string text, DateTime now)
    {
        if (!_seen.TryGetValue(text, out var s) || now - s.Start >= _window)
        {
            if (s is { Hidden: > 0 }) _ended.Add((text, s.Hidden));
            _seen[text] = new Seen { Start = now, Shown = 1 };
            return true;
        }
        if (s.Shown < _allow) { s.Shown++; return true; }
        s.Hidden++;
        return false;
    }

    private readonly List<(string Text, int Hidden)> _ended = new();

    /// <summary>One line for each repeated message whose window has ended: how many were left out. Call it after each batch.</summary>
    public List<string> Summaries(DateTime now)
    {
        var lines = new List<string>();
        foreach (var (text, hidden) in _ended) lines.Add(Describe(text, hidden));
        _ended.Clear();
        List<string>? finished = null;
        foreach (var (text, s) in _seen)
        {
            if (now - s.Start < _window) continue;
            if (s.Hidden > 0) lines.Add(Describe(text, s.Hidden));
            (finished ??= new()).Add(text);
        }
        if (finished is not null) foreach (var text in finished) _seen.Remove(text);
        return lines;
    }

    internal static string Describe(string text, int hidden)
    {
        var shortened = text.Length <= 80 ? text : text[..79] + "…";
        return $"{hidden:N0} more identical line{(hidden == 1 ? "" : "s")} left out to keep Bunker responsive: {shortened}";
    }
}
