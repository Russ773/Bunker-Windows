using Bunker;
using Xunit;

/// <summary>The Chat page: telling whether the Bunker Chat plugin is on the server, and showing the plugin's messages as chat once.</summary>
public class ChatPageTests
{
    private static readonly DateTime Now = new(2026, 12, 27, 20, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("Usage: bunker.say <steamid> <name> <colour> <message>", ChatPluginState.Installed)]
    [InlineData("Admins only.", ChatPluginState.Installed)]
    [InlineData("Command 'bunker.say' not found", ChatPluginState.Missing)]
    [InlineData("Unknown command: bunker.say", ChatPluginState.Missing)]
    [InlineData("", ChatPluginState.Unknown)]
    [InlineData("   ", ChatPluginState.Unknown)]
    [InlineData(null, ChatPluginState.Unknown)]
    [InlineData("something else entirely", ChatPluginState.Unknown)]
    public void The_bare_command_tells_whether_the_plugin_is_there(string? reply, ChatPluginState expected) =>
        Assert.Equal(expected, ChatSender.ProbeResult(reply));

    [Fact]
    public void The_plugins_log_line_is_read_as_chat()
    {
        Assert.True(ChatSender.TryParsePluginLine("[Bunker Chat] [CHAT] Russ: hello: everyone\n", out var name, out var text));
        Assert.Equal("Russ", name);
        Assert.Equal("hello: everyone", text);
    }

    [Theory]
    [InlineData("[CHAT] Russ: hello")]
    [InlineData("[Bunker Chat] Loaded")]
    [InlineData("[Bunker Chat] [CHAT] Russ: ")]
    [InlineData("Russ: hello")]
    public void Other_lines_are_left_for_the_console(string line) =>
        Assert.False(ChatSender.TryParsePluginLine(line, out _, out _));

    [Fact]
    public void Your_own_message_is_not_shown_twice_but_a_repeat_later_is()
    {
        var echoes = new ChatEchoes();
        echoes.Add("Russ", "hello", Now);
        Assert.True(echoes.Consume("Russ", "hello", Now.AddSeconds(1)));
        Assert.False(echoes.Consume("Russ", "hello", Now.AddSeconds(2))); // only once
        echoes.Add("Russ", "again", Now);
        Assert.False(echoes.Consume("Russ", "again", Now.AddSeconds(20))); // too late: treated as a new message
    }

    [Fact]
    public void Another_admins_message_with_the_same_text_still_shows()
    {
        var echoes = new ChatEchoes();
        echoes.Add("Russ", "hi", Now);
        Assert.False(echoes.Consume("Lewis", "hi", Now));
    }

    [Fact]
    public void The_match_allows_for_what_the_plugin_strips()
    {
        var echoes = new ChatEchoes();
        echoes.Add("Russ", "look <here>", Now);
        Assert.True(echoes.Consume("Russ", "look here", Now));
        var longText = new string('a', 350);
        echoes.Add("Russ", longText, Now);
        Assert.True(echoes.Consume("Russ", longText[..300], Now));
    }
}
