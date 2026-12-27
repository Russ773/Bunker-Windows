using System.Diagnostics;
using System.Drawing;

namespace Bunker;

/// <summary>
/// The Chat page: only the game's chat, and a box to talk to players as you. It works through the Bunker Chat plugin, so when the server
/// doesn't have it the page says so and shows where to get it.
/// </summary>
public class ChatPage : Page
{
    public ChatPage(Core core) : base("Chat", "The game's chat on its own, and a box to talk to players as you (needs the Bunker Chat plugin on the server)", new ChatPageBody(core)) { }
}

internal sealed class ChatPageBody : Panel
{
    private readonly Core _core;
    private readonly Panel _chat;
    private readonly Panel _notice;
    private readonly Label _title = new() { AutoSize = true, MaximumSize = new Size(720, 0), Font = new Font("Segoe UI Semibold", 13f), ForeColor = Theme.Text, Margin = new Padding(0) };
    private readonly Label _intro = new() { AutoSize = true, MaximumSize = new Size(720, 0), ForeColor = Theme.Text, Margin = new Padding(0, 10, 0, 0) };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(720, 0), ForeColor = Theme.Muted, Font = Theme.Small, Margin = new Padding(0, 10, 0, 0) };
    private readonly Button _check = Theme.GhostButton("Check again");

    public ChatPageBody(Core core)
    {
        _core = core;
        BackColor = Theme.Bg;
        Padding = new Padding(6);

        var view = new ConsoleView(core, pluginOnly: true);
        var card = Card.Titled("Chat", view, view.HeaderActions);
        card.Dock = DockStyle.Fill;
        _chat = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
        _chat.Controls.Add(card);

        _notice = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel, Padding = new Padding(28, 24, 28, 20), AutoScroll = true };
        DarkScroll.Apply(_notice);
        _notice.Controls.Add(BuildNotice());

        Controls.Add(_chat);
        Controls.Add(_notice);
        Apply();
        _core.ChatPluginChanged += Apply;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _core.ChatPluginChanged -= Apply;
        base.Dispose(disposing);
    }

    private Control BuildNotice()
    {
        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = Theme.Panel, Location = new Point(28, 24) };
        flow.Controls.Add(_title);
        flow.Controls.Add(_intro);

        flow.Controls.Add(new Label { Text = "How to install it", Font = Theme.Semibold, ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(0, 22, 0, 0) });
        flow.Controls.Add(new Label
        {
            Text = "1.  Get BunkerChat.cs: open it on GitHub, or copy the plugin code straight from Bunker.\n" +
                   "2.  Save it as BunkerChat.cs in your server's  carbon/plugins  folder (Carbon) or  oxide/plugins  folder (Oxide/uMod). It loads by itself, with no restart.\n" +
                   "3.  Press Check again.",
            AutoSize = true, MaximumSize = new Size(720, 0), ForeColor = Theme.Text, Margin = new Padding(0, 8, 0, 0),
        });

        var github = Theme.PrimaryButton("Get it on GitHub");
        var copy = Theme.GhostButton("Copy plugin code");
        github.Width = 170;
        copy.Width = 170;
        _check.Width = 140;
        github.Height = copy.Height = _check.Height = 38;
        github.Margin = copy.Margin = new Padding(0, 0, 8, 0);
        _check.Margin = new Padding(0);
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Panel, Margin = new Padding(0, 18, 0, 0) };
        actions.Controls.AddRange(new Control[] { github, copy, _check });
        flow.Controls.Add(actions);
        flow.Controls.Add(_status);
        flow.Controls.Add(new Label
        {
            Text = $"The plugin is free and open source (MIT), part of the Bunker project: {ChatSender.PluginPage}\n" +
                   "It adds one admin-only command, bunker.say, and nothing else. Settings → Chat sets the name and colour your messages show with.",
            AutoSize = true, MaximumSize = new Size(720, 0), ForeColor = Theme.Muted, Font = Theme.Small, Margin = new Padding(0, 22, 0, 0),
        });

        github.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(ChatSender.PluginPage) { UseShellExecute = true }); }
            catch { Say("Couldn't open the browser. The address is " + ChatSender.PluginPage, Theme.Err); }
        };
        copy.Click += (_, _) =>
        {
            var source = ChatSender.PluginSource();
            if (source.Length == 0) { Say("The plugin code is missing from this build. Use Get it on GitHub instead.", Theme.Err); return; }
            try { Clipboard.SetText(source); Say("Copied. Paste it into a new file named BunkerChat.cs in the plugins folder on your server.", Theme.Ok); }
            catch { Say("Couldn't use the clipboard. Use Get it on GitHub instead.", Theme.Err); }
        };
        _check.Click += async (_, _) =>
        {
            Say("Checking...", Theme.Muted);
            var state = await _core.CheckChatPluginAsync();
            if (IsDisposed) return;
            if (state == ChatPluginState.Missing) Say("Still not found. Check the file is named BunkerChat.cs and is in the plugins folder, then try again.", Theme.Warn);
            else if (state == ChatPluginState.Unknown) Say("The server didn't answer. Try again in a moment.", Theme.Warn);
        };
        return flow;
    }

    private void Say(string text, Color colour)
    {
        _status.Text = text;
        _status.ForeColor = colour;
    }

    /// <summary>The chat while the plugin is there (or before Bunker knows), and the install steps when it isn't or can't be checked.</summary>
    private void Apply()
    {
        var state = _core.ChatPlugin;
        var showNotice = state is ChatPluginState.Missing or ChatPluginState.Unknown;
        if (showNotice)
        {
            var server = _core.Settings.ActiveServer?.DisplayName ?? "this server";
            _title.Text = state == ChatPluginState.Missing
                ? $"The Bunker Chat plugin isn't installed on {server}"
                : $"Bunker couldn't tell whether the Bunker Chat plugin is installed on {server}";
            _intro.Text = "The Chat page talks to players through Bunker Chat, a small plugin for Carbon or Oxide. With it, your messages show in game " +
                          "with your name, colour and Steam picture, like a player's, instead of as SERVER. The Chat page needs it to work.";
            _check.Enabled = _core.State == ConnState.Connected;
            if (_status.ForeColor == Theme.Ok) Say("", Theme.Muted);
        }
        _notice.Visible = showNotice;
        _chat.Visible = !showNotice;
    }
}
