using System.Diagnostics;
using System.Drawing;

namespace Bunker;

/// <summary>One text box in a <see cref="PromptForm"/>.</summary>
public sealed record PromptField(string Label, string Default = "", string Placeholder = "", bool DigitsOnly = false, string[]? Suggestions = null, bool Multiline = false, Core? ItemSearchFor = null, string[]? Choices = null);

/// <summary>A small themed dialog that asks for one or two pieces of text, such as a reason or an item and amount, or for one of a few choices.</summary>
public class PromptForm : Form
{
    private readonly ModernField?[] _fields;
    private readonly Func<string>[] _values;

    /// <summary>What was typed in each field. A field with choices gives the number of the one picked ("0" for the first).</summary>
    public string[] Values => _values.Select(v => v()).ToArray();

    public PromptForm(string title, string message, string okText, params PromptField[] fields)
    {
        Theme.Apply(this);
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;

        var ok = Theme.PrimaryButton(okText);
        var cancel = Theme.GhostButton("Cancel");
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(28, 22, 28, 16) };
        if (message.Length > 0)
            flow.Controls.Add(new Label { Text = message, ForeColor = Theme.Text, AutoSize = true, MaximumSize = new Size(444, 0), Margin = new Padding(0, 0, 0, 6) });

        _fields = new ModernField?[fields.Length];
        _values = new Func<string>[fields.Length];
        var extraHeight = 0;
        for (var i = 0; i < fields.Length; i++)
        {
            var f = fields[i];
            flow.Controls.Add(new Label { Text = f.Label, ForeColor = Theme.Muted, Font = Theme.Small, AutoSize = true, Margin = new Padding(0, 8, 0, 3) });
            if (f.Choices is { Length: > 0 } choices)
            {
                var row = new FlowLayoutPanel { Width = 444, AutoSize = true, WrapContents = true, BackColor = Theme.Bg, Margin = new Padding(0) };
                var radios = choices.Select((c, n) => new RadioButton { Text = c, AutoSize = true, ForeColor = Theme.Text, Cursor = Cursors.Hand, Checked = n.ToString() == f.Default || (n == 0 && f.Default.Length == 0), Margin = new Padding(0, 2, 16, 4) }).ToArray();
                row.Controls.AddRange(radios);
                flow.Controls.Add(row);
                _values[i] = () => Array.FindIndex(radios, r => r.Checked).ToString();
                extraHeight += 30 * ((choices.Length + 3) / 4) - 34;
                continue;
            }
            var box = f.ItemSearchFor is { } itemCore ? new ItemPicker(itemCore) { Width = 444, Text = f.Default } : new ModernField { Width = 444, Text = f.Default };
            if (f.Placeholder.Length > 0) box.Box.PlaceholderText = f.Placeholder;
            if (f.DigitsOnly) box.Box.KeyPress += (_, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; };
            if (f.Suggestions is { Length: > 0 })
            {
                var source = new AutoCompleteStringCollection();
                source.AddRange(f.Suggestions);
                box.Box.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
                box.Box.AutoCompleteSource = AutoCompleteSource.CustomSource;
                box.Box.AutoCompleteCustomSource = source;
            }
            _fields[i] = box;
            _values[i] = () => box.Text.Trim();
            flow.Controls.Add(box);
        }

        var bar = new FlowLayoutPanel { Width = 444, Height = 48, Margin = new Padding(0, 16, 0, 0), BackColor = Theme.Bg };
        ok.Margin = new Padding(0, 0, 8, 0);
        bar.Controls.Add(ok);
        bar.Controls.Add(cancel);
        flow.Controls.Add(bar);

        Controls.Add(flow);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 4, BackColor = Theme.Accent });
        AcceptButton = ok;
        CancelButton = cancel;
        ClientSize = new Size(500, 120 + (message.Length > 0 ? 40 + message.Length / 60 * 18 : 0) + fields.Length * 66 + extraHeight);
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Shown += (_, _) => { if (_fields.FirstOrDefault(f => f is not null) is { } first) { first.Box.Focus(); first.Box.SelectAll(); } };
    }

    /// <summary>Shows the dialog and returns what was typed, or null if it was cancelled.</summary>
    public static string[]? Ask(IWin32Window? owner, string title, string message, string okText, params PromptField[] fields)
    {
        using var form = new PromptForm(title, message, okText, fields);
        return form.ShowDialog(owner) == DialogResult.OK ? form.Values : null;
    }
}

/// <summary>Who the player menu is for. Players who are not online can still be copied, looked up, banned or given a note.</summary>
public sealed record PlayerTarget(string SteamId, string Name, int? Ping, bool Online);

/// <summary>The right-click menu for a player: copy, open their Steam profile, moderate, teleport, give items and keep a note.</summary>
public static class PlayerMenu
{
    /// <summary>Gives a grid of players a themed right-click menu. The selected player is read from <paramref name="selected"/> each time it opens.</summary>
    /// <summary>For a table of players who are online right now.</summary>
    public static void Attach(Control grid, Core core, Func<PlayerInfo?> selected) =>
        Attach(grid, core, () => selected() is { } p ? new PlayerTarget(p.SteamId, p.Name, p.Ping, true) : null);

    /// <summary>For a table of online players where several can be picked at once: with more than one picked, the menu acts on all of them.</summary>
    public static void Attach(Control grid, Core core, Func<PlayerInfo?> selected, Func<List<PlayerInfo>> selectedMany) =>
        Attach(grid, core, () => selected() is { } p ? new PlayerTarget(p.SteamId, p.Name, p.Ping, true) : null, selectedMany);

    /// <summary>For any table of players, such as the player database, where some are offline.</summary>
    public static void Attach(Control grid, Core core, Func<PlayerTarget?> selected, Func<List<PlayerInfo>>? selectedMany = null)
    {
        var menu = new ContextMenuStrip { BackColor = Theme.Input, ForeColor = Theme.Text, Renderer = new DarkMenuRenderer(), ShowImageMargin = false };
        menu.Opening += (_, e) =>
        {
            if (selectedMany?.Invoke() is { Count: > 1 } group) { RebuildGroup(menu, core, group, grid); return; }
            if (selected() is not { } player) { e.Cancel = true; return; }
            Rebuild(menu, core, player, grid);
        };
        grid.ContextMenuStrip = menu;
    }

    /// <summary>The menu for several players at once: kick, mute, unmute, teleport them all to someone, give them items, or watch them all.</summary>
    internal static void RebuildGroup(ContextMenuStrip menu, Core core, List<PlayerInfo> group, Control owner)
    {
        menu.Items.Clear();
        var form = owner.FindForm();
        var connected = core.State == ConnState.Connected;
        var ids = group.Select(p => p.SteamId).ToList();
        menu.Items.Add(Heading($"{group.Count} players selected"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item($"Kick all {group.Count}...", () => _ = KickGroupAsync(core, form, group), connected));
        menu.Items.Add(Item($"Mute all {group.Count}", () => _ = RunGroupAsync(core, form, $"Mute {group.Count} players?", GroupAction.Mute(ids, true)), connected));
        menu.Items.Add(Item($"Unmute all {group.Count}", () => _ = RunGroupAsync(core, form, $"Unmute {group.Count} players?", GroupAction.Mute(ids, false)), connected));
        menu.Items.Add(new ToolStripSeparator());
        var to = Item("Teleport them all to", null, connected);
        foreach (var target in core.Monitor.Players.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            to.DropDownItems.Add(Item(Short(target.Name), () => _ = RunGroupAsync(core, form, $"Teleport {group.Count(g => g.SteamId != target.SteamId)} players to {target.Name}?", GroupAction.TeleportTo(ids, target.SteamId))));
        if (to.DropDownItems.Count == 0) to.Enabled = false;
        menu.Items.Add(to);
        menu.Items.Add(Item("Give items with Mass give...", () => GiveItemsView.OpenMassGive(core, form, ids), connected));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Add them all to the watch list", () =>
        {
            foreach (var p in group.Where(p => !WatchList.Contains(core.Settings, p.SteamId))) core.Settings.WatchList.Add(new WatchEntry { SteamId = p.SteamId, Name = p.Name, AddedUtc = DateTime.UtcNow });
            core.Settings.Save();
            core.RaiseWatchListChanged();
        }));
        menu.Items.Add(Item("Copy their Steam IDs", () => SafeCopy(string.Join(Environment.NewLine, ids))));
    }

    private static async Task KickGroupAsync(Core core, IWin32Window? owner, List<PlayerInfo> group)
    {
        var asked = PromptForm.Ask(owner, "Kick players", $"Kick {group.Count} players: {WatchText.PlayerLine(group.Select(p => p.Name).ToList(), 5)}?", "Kick all",
            new PromptField("Reason (they all see this)", "Kicked by admin"));
        if (asked is null) return;
        await SendAllAsync(core, GroupAction.Kick(group.Select(p => p.SteamId), asked[0]));
    }

    private static async Task RunGroupAsync(Core core, IWin32Window? owner, string question, List<string> commands)
    {
        if (commands.Count == 0) return;
        if (MessageBox.Show(owner, question, "Several players", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        await SendAllAsync(core, commands);
    }

    /// <summary>Sends one command per player, a moment apart so the server is not hit all at once.</summary>
    private static async Task SendAllAsync(Core core, List<string> commands)
    {
        foreach (var c in commands)
        {
            if (core.State != ConnState.Connected) return;
            await core.SendCommandAsync(c);
            await Task.Delay(MassGive.Gap);
        }
    }

    private static ToolStripMenuItem Item(string text, Action? click, bool enabled = true, Color? colour = null)
    {
        var item = new ToolStripMenuItem(text) { BackColor = Theme.Input, ForeColor = colour ?? Theme.Text, Enabled = enabled };
        if (click is not null) item.Click += (_, _) => click();
        return item;
    }

    private static ToolStripMenuItem Heading(string text) => Item(text, null, enabled: false, colour: Theme.Muted);

    internal static void Rebuild(ContextMenuStrip menu, Core core, PlayerTarget p, Control owner)
    {
        menu.Items.Clear();
        var form = owner.FindForm();
        var connected = core.State == ConnState.Connected;
        var online = connected && p.Online; // kick, mute, teleport and give need the player to be on the server now
        var safeId = p.SteamId.All(char.IsDigit);

        menu.Items.Add(Heading(p.Online && p.Ping is { } ping ? $"{p.Name}   ·   {ping} ms" : p.Online ? p.Name : $"{p.Name}   ·   offline"));
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add(Item("Copy name", () => SafeCopy(p.Name)));
        menu.Items.Add(Item("Copy Steam ID", () => SafeCopy(p.SteamId)));
        menu.Items.Add(Item("Open Steam profile", () =>
        {
            try { Process.Start(new ProcessStartInfo($"https://steamcommunity.com/profiles/{p.SteamId}") { UseShellExecute = true }); } catch { }
        }, enabled: safeId));
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add(Item("Kick...", () => _ = Moderate(core, form, p, "kick"), online && safeId));
        menu.Items.Add(Item("Ban...", () => _ = Moderate(core, form, p, "ban"), connected && safeId, Theme.Err)); // a ban works for players who are offline too
        menu.Items.Add(Item("Mute", () => _ = Moderate(core, form, p, "mute"), online && safeId));
        menu.Items.Add(Item("Unmute", () => _ = Moderate(core, form, p, "unmute"), online && safeId));
        menu.Items.Add(new ToolStripSeparator());

        var others = core.Monitor.Players.Where(o => o.SteamId != p.SteamId && o.SteamId.All(char.IsDigit))
            .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).Take(40).ToList();
        var sendTo = Item($"Teleport {Short(p.Name)} to...", null, online && safeId && others.Count > 0);
        var bring = Item($"Teleport to {Short(p.Name)}...", null, online && safeId && others.Count > 0);
        foreach (var o in others)
        {
            var other = o;
            sendTo.DropDownItems.Add(Item(other.Name, () => _ = core.SendCommandAsync($"teleport \"{p.SteamId}\" \"{other.SteamId}\"")));
            bring.DropDownItems.Add(Item(other.Name, () => _ = core.SendCommandAsync($"teleport \"{other.SteamId}\" \"{p.SteamId}\"")));
        }
        foreach (var sub in new[] { sendTo, bring }) sub.DropDown.BackColor = Theme.Input;
        menu.Items.Add(sendTo);
        menu.Items.Add(bring);
        menu.Items.Add(Item("Give item...", () => _ = GiveItem(core, form, p), online && safeId));
        menu.Items.Add(Item("Combat log...", () => CombatLogForm.Open(core, p, form), connected && safeId));
        menu.Items.Add(new ToolStripSeparator());

        var rights = Item("Admin rights", null, connected && safeId);
        foreach (var change in AdminRights.Changes)
            rights.DropDownItems.Add(Item(change.Label, () => _ = ChangeRightsAsync(core, form, p, change), colour: change.Dangerous ? Theme.Err : null));
        menu.Items.Add(rights);
        var watched = WatchList.Contains(core.Settings, p.SteamId);
        menu.Items.Add(Item(watched ? "Remove from watch list" : "Add to watch list", () => WatchList.Toggle(core, p.SteamId, p.Name), safeId));

        menu.Items.Add(Item("Add or edit note...", () => EditNote(core, form, p)));
    }

    private static string Short(string name) => name.Length <= 18 ? name : name[..17] + "…";

    private static void SafeCopy(string text)
    {
        try { Clipboard.SetText(text); } catch { /* the clipboard can be busy */ }
    }

    internal static async Task Moderate(Core core, IWin32Window? owner, PlayerTarget p, string verb)
    {
        switch (verb)
        {
            case "ban":
                await BanAsync(core, owner, p.SteamId, p.Name);
                break;
            case "kick":
            {
                var asked = PromptForm.Ask(owner, "Kick player", $"Kick {p.Name} ({p.SteamId})?", "Kick",
                    new PromptField("Reason (the player sees this)", "Kicked by admin"));
                if (asked is null) return;
                await core.SendCommandAsync($"kick \"{p.SteamId}\" {Cmd.Quote(asked[0].Length == 0 ? "Kicked by admin" : asked[0])}");
                break;
            }
            default:
            {
                var label = verb == "mute" ? "Mute" : "Unmute";
                if (MessageBox.Show(owner, $"{label} {p.Name}?", $"{label} player", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                await core.SendCommandAsync($"{verb} \"{p.SteamId}\"");
                break;
            }
        }
    }

    /// <summary>
    /// Asks for a reason and how long (for good, or 1 day to 30 days), then bans and saves the server config so the ban survives a restart.
    /// Returns false if it was cancelled.
    /// </summary>
    internal static async Task<bool> BanAsync(Core core, IWin32Window? owner, string steamId, string name, string reason = "Banned by admin")
    {
        var asked = PromptForm.Ask(owner, "Ban player", $"Ban {name} ({steamId})? A timed ban is lifted by the server when it runs out.", "Ban",
            new PromptField("Reason (the player sees this)", reason),
            new PromptField("How long", "0", Choices: BanLength.Options.Select(o => o.Label).ToArray()));
        if (asked is null) return false;
        var days = BanLength.Options[Math.Clamp(int.TryParse(asked[1], out var n) ? n : 0, 0, BanLength.Options.Length - 1)].Days;
        await core.SendCommandAsync(BanLength.Command(steamId, name, asked[0], days));
        await core.SendCommandAsync("server.writecfg"); // without this, bans can be lost when the server restarts
        return true;
    }

    internal static async Task GiveItem(Core core, IWin32Window? owner, PlayerTarget p)
    {
        while (true)
        {
            var asked = PromptForm.Ask(owner, "Give item", $"Give an item to {p.Name}.", "Give",
                new PromptField("Item (type to search)", "", ItemSearchFor: core),
                new PromptField("Amount", "100", DigitsOnly: true));
            if (asked is null) return;
            if (!GiveItemsView.SafeItem.IsMatch(asked[0])) { MessageBox.Show(owner, "Enter an item shortname such as wood or rifle.ak (letters, numbers, dots and dashes only).", "Give item"); continue; }
            if (!int.TryParse(asked[1], out var amount) || amount is < 1 or > 100000) { MessageBox.Show(owner, "The amount must be a number from 1 to 100,000.", "Give item"); continue; }
            await core.SendCommandAsync($"inventory.giveto \"{p.SteamId}\" \"{asked[0]}\" {amount}");
            return;
        }
    }

    private static async Task ChangeRightsAsync(Core core, IWin32Window? owner, PlayerTarget p, AdminRights.Change change)
    {
        var what = change.Dangerous
            ? $"Make {p.Name} an owner? Owners have full admin rights: they can ban, give items, spawn anything and run any command."
            : $"{change.Label} for {p.Name}?";
        if (MessageBox.Show(owner, what + "\n\nThe server config is saved afterwards. The player may need to reconnect for it to take effect.", "Admin rights",
                MessageBoxButtons.YesNo, change.Dangerous ? MessageBoxIcon.Warning : MessageBoxIcon.Question) != DialogResult.Yes) return;
        await core.SendCommandAsync(AdminRights.Command(change, p.SteamId, p.Name));
        await core.SendCommandAsync("server.writecfg");
    }

    private static void EditNote(Core core, IWin32Window? owner, PlayerTarget p)
    {
        var existing = core.Tracker.Records.FirstOrDefault(r => r.SteamId == p.SteamId)?.Note ?? "";
        var asked = PromptForm.Ask(owner, "Player note", $"A private note about {p.Name}. It is saved on this PC and shown in the Player database.", "Save",
            new PromptField("Note", existing));
        if (asked is not null) core.Tracker.SetNote(p.SteamId, asked[0]);
    }
}
