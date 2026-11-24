using Bunker;
using Xunit;

public class FloodGuardTests
{
    private static readonly DateTime T0 = new(2026, 11, 24, 9, 41, 50);
    private const string Spam = "Server Exception: BaseOven.BudgetedUpdate";

    [Fact]
    public void A_line_is_shown_a_few_times_then_counted()
    {
        var g = new FloodGuard(allowPerWindow: 3);
        var shown = Enumerable.Range(0, 1000).Count(i => g.Allow(Spam, T0.AddMilliseconds(i)));
        Assert.Equal(3, shown);
    }

    [Fact]
    public void The_hidden_ones_are_reported_in_one_line_when_the_window_ends()
    {
        var g = new FloodGuard(3, TimeSpan.FromSeconds(1));
        for (var i = 0; i < 1000; i++) g.Allow(Spam, T0.AddMilliseconds(i % 900));

        Assert.Empty(g.Summaries(T0.AddMilliseconds(500))); // still inside the window
        var lines = g.Summaries(T0.AddSeconds(2));
        var line = Assert.Single(lines);
        Assert.StartsWith("997 more identical lines left out", line);
        Assert.EndsWith(Spam, line);
        Assert.Empty(g.Summaries(T0.AddSeconds(3))); // reported once
    }

    [Fact]
    public void Different_lines_are_counted_separately()
    {
        var g = new FloodGuard(3);
        var a = Enumerable.Range(0, 50).Count(i => g.Allow("A", T0.AddMilliseconds(i)));
        var b = Enumerable.Range(0, 50).Count(i => g.Allow("B", T0.AddMilliseconds(i)));
        Assert.Equal(3, a);
        Assert.Equal(3, b);
    }

    [Fact]
    public void A_new_window_shows_the_line_again_and_keeps_the_count_from_the_old_one()
    {
        var g = new FloodGuard(3, TimeSpan.FromSeconds(1));
        for (var i = 0; i < 10; i++) g.Allow(Spam, T0);
        Assert.True(g.Allow(Spam, T0.AddSeconds(1.5)));
        Assert.Contains("7 more identical lines", Assert.Single(g.Summaries(T0.AddSeconds(1.6))));
    }

    [Fact]
    public void Ordinary_repeats_that_stay_under_the_allowance_are_never_touched()
    {
        var g = new FloodGuard(3);
        Assert.True(g.Allow("Saved 12 entities", T0));
        Assert.True(g.Allow("Saved 12 entities", T0.AddSeconds(5)));
        Assert.True(g.Allow("Saved 12 entities", T0.AddSeconds(10)));
        Assert.Empty(g.Summaries(T0.AddSeconds(20)));
    }

    [Fact]
    public void A_single_hidden_line_is_described_in_the_singular_and_long_text_is_shortened()
    {
        Assert.StartsWith("1 more identical line left out", FloodGuard.Describe("x", 1));
        Assert.EndsWith("…", FloodGuard.Describe(new string('y', 200), 5));
    }
}
