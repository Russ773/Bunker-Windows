using System.Reflection;

namespace Bunker;

/// <summary>Builds the commands that post chat from the Chat panel, as you (name, Steam ID, colour) or as plain "say".</summary>
public static class ChatSender
{
    public const string PluginUrl = "https://raw.githubusercontent.com/Russ773/Bunker-Windows/main/plugins/BunkerChat.cs";
    /// <summary>The plugin's page on GitHub, for people to read and download it.</summary>
    public const string PluginPage = "https://github.com/Russ773/Bunker-Windows/blob/main/plugins/BunkerChat.cs";
    /// <summary>What the plugin uses when no name is given.</summary>
    public const string FallbackName = "Admin";

    /// <summary>
    /// What the reply to a bare "bunker.say" says about the plugin. With the plugin it answers with its usage line (and posts nothing);
    /// without it the server says the command is unknown. Anything else (an empty reply, say) can't be read either way.
    /// </summary>
    public static ChatPluginState ProbeResult(string? reply)
    {
        if (string.IsNullOrWhiteSpace(reply)) return ChatPluginState.Unknown;
        if (LooksUnknown(reply)) return ChatPluginState.Missing;
        if (reply.Contains("bunker.say", StringComparison.OrdinalIgnoreCase) || reply.Contains("Admins only", StringComparison.OrdinalIgnoreCase)) return ChatPluginState.Installed;
        return ChatPluginState.Unknown;
    }

    private static readonly System.Text.RegularExpressions.Regex PluginLine = new(@"^\[Bunker Chat\] \[CHAT\] (?<name>.{1,40}?): (?<text>.*)$");

    /// <summary>
    /// The plugin writes every message it posts to the server log as "[Bunker Chat] [CHAT] name: message". That is chat (another admin's,
    /// from their copy of Bunker), so it is shown as chat rather than as a console line.
    /// </summary>
    public static bool TryParsePluginLine(string line, out string name, out string text)
    {
        var m = PluginLine.Match(line.TrimEnd('\n', '\r'));
        name = m.Success ? m.Groups["name"].Value : "";
        text = m.Success ? m.Groups["text"].Value : "";
        return m.Success && text.Length > 0;
    }
    public const string DefaultColour = "#af5";

    public static bool IsSteamId(string? text) => text is { Length: 17 } && text.All(char.IsDigit);

    /// <summary>The colour as "#rrggbb"-style text the game understands, or the admin green if it is not a colour.</summary>
    public static string ColourOrDefault(string? colour) =>
        Theme.ParseHex(colour) is null ? DefaultColour : "#" + colour!.Trim().TrimStart('#');

    public const string DefaultTagColour = "#5af";

    /// <summary>Like <see cref="ColourOrDefault"/>, for the colour of plugin prefixes such as [ADMIN] (blue unless you choose otherwise).</summary>
    public static string TagColourOrDefault(string? colour) =>
        Theme.ParseHex(colour) is null ? DefaultTagColour : "#" + colour!.Trim().TrimStart('#');

    /// <summary>The command for the Bunker Chat plugin on the server: <c>bunker.say steamid "name" "colour" "message"</c>.</summary>
    public static string PluginCommand(string steamId, string name, string colour, string message) =>
        $"bunker.say {(IsSteamId(steamId) ? steamId : "0")} {Cmd.Quote(name)} {Cmd.Quote(ColourOrDefault(colour))} {Cmd.Quote(message)}";

    /// <summary>The plain command Rust has built in. It always posts as SERVER, so a name is added to the text when you have one.</summary>
    public static string SayCommand(string name, string message) =>
        name.Trim().Length == 0 ? "say " + message : "say " + Cmd.Quote(name.Trim() + ": " + message);

    /// <summary>True when a server reply means it does not know the command (the plugin is not installed).</summary>
    public static bool LooksUnknown(string reply) =>
        reply.Contains("unknown command", StringComparison.OrdinalIgnoreCase) || reply.Contains("not found", StringComparison.OrdinalIgnoreCase);

    /// <summary>The source code of the Bunker Chat server plugin, built into the app so it can be copied without a download.</summary>
    public static string PluginSource()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("BunkerChat.cs");
        if (stream is null) return "";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>Whether the connected server has the Bunker Chat plugin.</summary>
public enum ChatPluginState { NotConnected, Checking, Installed, Missing, Unknown }

/// <summary>
/// Messages you sent through the plugin, remembered for a few seconds. The plugin also writes each one to the server log, and that line
/// would otherwise show your message twice.
/// </summary>
public sealed class ChatEchoes
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(15);
    private readonly List<(string Name, string Text, DateTime At)> _sent = new();

    public void Add(string name, string text, DateTime nowUtc)
    {
        _sent.RemoveAll(s => nowUtc - s.At > Window);
        _sent.Add((name.Trim(), text.Trim(), nowUtc));
    }

    /// <summary>True (and forgets it) when this is the log line of a message you just sent.</summary>
    public bool Consume(string name, string text, DateTime nowUtc)
    {
        _sent.RemoveAll(s => nowUtc - s.At > Window);
        // The plugin trims the name to 40 and the message to 300 characters and drops < and >, so compare what it would have posted.
        var i = _sent.FindIndex(s => Same(s.Name, name, 40) && Same(s.Text, text, 300));
        if (i < 0) return false;
        _sent.RemoveAt(i);
        return true;
    }

    private static bool Same(string sent, string logged, int max)
    {
        var cleaned = new string(sent.Where(c => !char.IsControl(c) && c != '<' && c != '>').ToArray());
        if (cleaned.Length > max) cleaned = cleaned[..max];
        return string.Equals(cleaned.Trim(), logged.Trim(), StringComparison.Ordinal);
    }
}
