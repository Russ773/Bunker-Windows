using System.Drawing;
using System.Text.RegularExpressions;

namespace Bunker;

/// <summary>One line of a give list: an item shortname and how many.</summary>
public sealed class KitItem
{
    public string Item { get; set; } = "";
    public int Amount { get; set; } = 1;
}

/// <summary>A saved give list, such as a starter kit, kept in the settings for reuse.</summary>
public sealed class GiveKit
{
    public string Name { get; set; } = "";
    public List<KitItem> Items { get; set; } = new();
}

/// <summary>
/// The rules behind Mass give: building the list, the commands it turns into, and saved kits. Kept apart from the window so they can be tested.
/// Everyone gets each item with one inventory.giveall; a chosen group gets inventory.giveto per player per item, player by player, so stopping
/// part way leaves each player with the whole list or nothing.
/// </summary>
public static class MassGive
{
    public const int MaxItems = 30;
    public const int MaxAmount = 100_000;
    public const int MaxKitName = 40;

    /// <summary>Time between commands, so a long list does not swamp the server.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(60);

    private static readonly Regex PlayerId = new(@"^\d{5,20}$", RegexOptions.Compiled);

    /// <summary>Adds an item, or tops up its amount if it is already on the list. Returns what is wrong, or null when it was added.</summary>
    public static string? Add(List<KitItem> list, string item, int amount)
    {
        item = (item ?? "").Trim();
        if (!GiveItemsView.SafeItem.IsMatch(item)) return "Enter an item shortname such as wood or rifle.ak (letters, numbers, dots and dashes only).";
        if (amount is < 1 or > MaxAmount) return $"The amount must be a number from 1 to {MaxAmount:N0}.";
        var existing = list.FirstOrDefault(i => i.Item.Equals(item, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) { existing.Amount = Math.Min(MaxAmount, existing.Amount + amount); return null; }
        if (list.Count >= MaxItems) return $"A list can hold up to {MaxItems} items.";
        list.Add(new KitItem { Item = item, Amount = amount });
        return null;
    }

    /// <summary>The console commands for giving the list to everyone online, or to each of the given players.</summary>
    public static List<string> Commands(IEnumerable<KitItem> items, bool everyone, IEnumerable<string> steamIds)
    {
        var valid = items.Where(i => GiveItemsView.SafeItem.IsMatch(i.Item) && i.Amount is >= 1 and <= MaxAmount).ToList();
        if (everyone) return valid.Select(i => $"inventory.giveall \"{i.Item}\" {i.Amount}").ToList();
        return steamIds.Where(id => PlayerId.IsMatch(id)).Distinct()
            .SelectMany(id => valid.Select(i => $"inventory.giveto \"{id}\" \"{i.Item}\" {i.Amount}"))
            .ToList();
    }

    /// <summary>A short description of the list for messages, such as "wood x10,000, stones x10,000 and 3 more".</summary>
    public static string Describe(IReadOnlyList<KitItem> items, int show = 3)
    {
        if (items.Count == 0) return "nothing";
        var named = items.Take(show).Select(i => $"{i.Item} x{i.Amount:N0}").ToList();
        var rest = items.Count - named.Count;
        if (rest > 0) return string.Join(", ", named) + $" and {rest} more";
        return named.Count == 1 ? named[0] : string.Join(", ", named.Take(named.Count - 1)) + " and " + named[^1];
    }

    /// <summary>About how long the commands take to send.</summary>
    public static TimeSpan Duration(int commands) => TimeSpan.FromMilliseconds(Math.Max(0, commands - 1) * Gap.TotalMilliseconds);

    /// <summary>Saves the list under a name, replacing a kit of the same name. Returns what is wrong, or null when saved.</summary>
    public static string? SaveKit(List<GiveKit> kits, string name, IEnumerable<KitItem> items)
    {
        name = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (name.Length == 0) return "Give the kit a name.";
        if (name.Length > MaxKitName) return $"Kit names can be up to {MaxKitName} characters.";
        var copy = items.Select(i => new KitItem { Item = i.Item, Amount = i.Amount }).ToList();
        if (copy.Count == 0) return "Add some items before saving a kit.";
        var existing = kits.FirstOrDefault(k => k.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));
        if (existing is not null) { existing.Name = name; existing.Items = copy; }
        else kits.Add(new GiveKit { Name = name, Items = copy });
        return null;
    }
}

/// <summary>
/// Mass give: build a list of items (or load a saved kit), choose everyone online or a ticked group of players, and give the lot.
/// The commands go out one after another with a Stop button, and the console gets one line at the start and one at the end.
/// </summary>
public sealed class MassGiveForm : Form
{
    private readonly Core _core;
    private readonly List<KitItem> _items = new();
    private readonly ItemPicker _item;
    private readonly ModernField _amount = new();
    private readonly Button _add = Theme.GhostButton("Add");
    private readonly DarkGrid _grid = new();
    private readonly Button _kits = Theme.GhostButton("Kits  ▾");
    private readonly Button _clear = Theme.GhostButton("Clear");
    private readonly Label _itemsNote = new() { AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small, Margin = new Padding(8, 10, 0, 0) };
    private readonly RadioButton _everyone = new() { AutoSize = true, ForeColor = Theme.Text, Cursor = Cursors.Hand, Checked = true, Margin = new Padding(0, 2, 0, 4) };
    private readonly RadioButton _chosen = new() { Text = "Only the players I tick", AutoSize = true, ForeColor = Theme.Text, Cursor = Cursors.Hand, Margin = new Padding(0, 2, 0, 8) };
    private readonly FlowLayoutPanel _players = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Input, Padding = new Padding(10, 8, 10, 8) };
    private readonly HashSet<string> _ticked = new();
    private readonly Label _status = new() { Dock = DockStyle.Fill, ForeColor = Theme.Muted, Font = Theme.Small, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button _give = Theme.PrimaryButton("Give");
    private readonly Button _close = Theme.GhostButton("Close");
    private CancellationTokenSource? _run;

    public MassGiveForm(Core core, IEnumerable<string>? tickFirst = null)
    {
        _core = core;
        _item = new ItemPicker(core, "Search items, e.g. wood or rifle");
        Theme.Apply(this);
        Text = "Mass give";
        ShowInTaskbar = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(940, 600);
        MinimumSize = new Size(820, 520);

        if (tickFirst is not null) foreach (var id in tickFirst) _ticked.Add(id);

        var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.Bg, Padding = new Padding(24, 18, 24, 6) };
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        columns.Controls.Add(BuildItems(), 0, 0);
        columns.Controls.Add(BuildPlayers(), 1, 0);
        if (_ticked.Count > 0) _chosen.Checked = true; // only once both choices share a parent, or each stays on

        var bar = new Panel { Dock = DockStyle.Bottom, Height = 62, BackColor = Theme.Bg, Padding = new Padding(24, 12, 24, 14) };
        _give.Dock = _close.Dock = DockStyle.Right;
        _give.Width = 120;
        bar.Controls.Add(_status);
        bar.Controls.Add(_give);
        bar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
        bar.Controls.Add(_close);

        Controls.Add(columns);
        Controls.Add(bar);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 4, BackColor = Theme.Accent });
        CancelButton = _close; // no AcceptButton: Enter adds the item being typed, it never gives

        _give.Click += async (_, _) => await GiveOrStopAsync();
        _close.Click += (_, _) => Close();
        FormClosing += (_, _) => _run?.Cancel();
        _core.Monitor.Updated += RefreshPlayers;
        _core.StateChanged += ApplyEnabled;
        FormClosed += (_, _) => { _core.Monitor.Updated -= RefreshPlayers; _core.StateChanged -= ApplyEnabled; };

        RefreshItems();
        RefreshPlayers();
        ApplyEnabled();
    }

    private static Label Caption(string text) => new() { Text = text, Font = Theme.Semibold, ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };

    // ---------------------------------------------------------------- the list of items

    private Control BuildItems()
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Margin = new Padding(0, 0, 18, 0) };

        _grid.Dock = DockStyle.Fill;
        _grid.Columns.Add("Item", "Item");
        _grid.Columns.Add("Amount", "Amount");
        _grid.Columns.Add("Remove", "");
        _grid.Columns[0].FillWeight = 260;
        _grid.Columns[1].FillWeight = 90;
        _grid.Columns[2].FillWeight = 34;
        _grid.Columns[1].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        _grid.Columns[2].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        _grid.Columns[2].DefaultCellStyle.ForeColor = Theme.Muted;
        _grid.CellClick += (_, e) => { if (e.RowIndex >= 0 && e.ColumnIndex == 2) RemoveAt(e.RowIndex); };
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && e.ColumnIndex != 2) EditAt(e.RowIndex); };
        _grid.CellMouseMove += (_, e) => _grid.Cursor = e.RowIndex >= 0 && e.ColumnIndex == 2 ? Cursors.Hand : Cursors.Default;
        var gridHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel, Padding = new Padding(1) };
        gridHost.Controls.Add(_grid);

        // Item, amount and Add on one line, like the Give items widget.
        var entry = new TableLayoutPanel { Dock = DockStyle.Top, Height = 48, ColumnCount = 3, BackColor = Theme.Bg, Margin = new Padding(0) };
        entry.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        entry.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        entry.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
        _item.Dock = DockStyle.Fill;
        _item.Margin = new Padding(0, 0, 8, 0);
        _amount.Dock = DockStyle.Fill;
        _amount.Margin = new Padding(0, 0, 8, 0);
        _amount.Text = "100";
        _amount.Box.KeyPress += (_, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; };
        _add.Dock = DockStyle.Fill;
        _add.Margin = new Padding(0);
        entry.Controls.Add(_item, 0, 0);
        entry.Controls.Add(_amount, 1, 0);
        entry.Controls.Add(_add, 2, 0);
        _add.Click += (_, _) => AddFromBoxes();
        _amount.Box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddFromBoxes(); } };
        _item.ItemChosen += _ => _amount.Box.Focus();

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
        top.Controls.Add(Caption("What to give"));
        top.Controls.Add(new Label { Text = "Add items one at a time, or load a saved kit. Double-click a line to change it.", ForeColor = Theme.Muted, Font = Theme.Small, AutoSize = true, Margin = new Padding(0, 0, 0, 8) });

        var under = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(0, 10, 0, 0), BackColor = Theme.Bg, WrapContents = false };
        _kits.Height = _clear.Height = 36;
        _clear.Margin = new Padding(8, 0, 0, 0);
        under.Controls.Add(_kits);
        under.Controls.Add(_clear);
        under.Controls.Add(_itemsNote);
        _kits.Click += (_, _) => ShowKits();
        _clear.Click += (_, _) => { _items.Clear(); RefreshItems(); };

        panel.Controls.Add(gridHost);
        panel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10, BackColor = Theme.Bg });
        panel.Controls.Add(entry);
        panel.Controls.Add(top);
        panel.Controls.Add(under);
        return panel;
    }

    private void AddFromBoxes()
    {
        if (!int.TryParse(_amount.Text.Trim(), out var amount)) amount = 0;
        if (MassGive.Add(_items, _item.Shortname, amount) is { } problem) { Say(problem, Theme.Err); return; }
        _item.Text = "";
        _item.Box.Focus();
        Say("", Theme.Muted);
        RefreshItems();
    }

    private void RemoveAt(int row)
    {
        if (row < _items.Count) _items.RemoveAt(row);
        RefreshItems();
    }

    // Puts the line back in the boxes to be changed and added again.
    private void EditAt(int row)
    {
        if (row >= _items.Count) return;
        var line = _items[row];
        _items.RemoveAt(row);
        _item.Text = line.Item;
        _amount.Text = line.Amount.ToString();
        _amount.Box.Focus();
        _amount.Box.SelectAll();
        RefreshItems();
    }

    private void RefreshItems()
    {
        _grid.Rows.Clear();
        foreach (var i in _items)
        {
            var name = _core.Items.Find(i.Item)?.Name;
            var shown = name is null ? i.Item : name.Equals(i.Item, StringComparison.OrdinalIgnoreCase) ? name : $"{name}  ({i.Item})";
            _grid.Rows.Add(shown, i.Amount.ToString("N0"), "✕");
        }
        _grid.ClearSelection();
        _itemsNote.Text = _items.Count == 0 ? "Nothing on the list yet." : $"{_items.Count} item{(_items.Count == 1 ? "" : "s")} on the list";
        _clear.Enabled = _items.Count > 0 && _run is null;
    }

    private void ShowKits()
    {
        var kits = _core.Settings.GiveKits;
        var menu = new ContextMenuStrip { BackColor = Theme.Input, ForeColor = Theme.Text, Renderer = new DarkMenuRenderer(), ShowImageMargin = false };
        ToolStripMenuItem Item(string text, Action action, bool muted = false) => new(text, null, (_, _) => action()) { BackColor = Theme.Input, ForeColor = muted ? Theme.Muted : Theme.Text };

        foreach (var kit in kits.ToList())
            menu.Items.Add(Item($"{kit.Name}   ({kit.Items.Count} item{(kit.Items.Count == 1 ? "" : "s")})", () => LoadKit(kit)));
        if (kits.Count == 0) menu.Items.Add(Item("No saved kits yet", () => { }, muted: true));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Save this list as a kit...", SaveKit));
        if (kits.Count > 0)
        {
            var remove = Item("Remove a kit", () => { }, muted: true);
            foreach (var kit in kits.ToList())
                remove.DropDownItems.Add(Item(kit.Name, () => { kits.Remove(kit); _core.Settings.Save(); Say($"Removed the kit \"{kit.Name}\".", Theme.Muted); }));
            remove.DropDown.BackColor = Theme.Input;
            menu.Items.Add(remove);
        }
        menu.Show(_kits, new Point(0, _kits.Height));
    }

    private void LoadKit(GiveKit kit)
    {
        _items.Clear();
        foreach (var i in kit.Items) MassGive.Add(_items, i.Item, i.Amount);
        RefreshItems();
        Say($"Loaded the kit \"{kit.Name}\".", Theme.Ok);
    }

    private void SaveKit()
    {
        if (_items.Count == 0) { Say("Add some items before saving a kit.", Theme.Err); return; }
        while (true)
        {
            var asked = PromptForm.Ask(this, "Save kit", "A name for this list, such as Starter or Raid kit. A kit with the same name is replaced.", "Save", new PromptField("Kit name"));
            if (asked is null) return;
            if (MassGive.SaveKit(_core.Settings.GiveKits, asked[0], _items) is { } problem) { MessageBox.Show(this, problem, "Save kit"); continue; }
            _core.Settings.Save();
            Say($"Saved the kit \"{asked[0].Trim()}\".", Theme.Ok);
            return;
        }
    }

    // ---------------------------------------------------------------- who gets it

    private Control BuildPlayers()
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
        top.Controls.Add(Caption("Who gets it"));
        top.Controls.Add(_everyone);
        top.Controls.Add(_chosen);
        _everyone.CheckedChanged += (_, _) => ApplyEnabled();

        var links = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 30, Padding = new Padding(0, 8, 0, 0), BackColor = Theme.Bg, WrapContents = false };
        links.Controls.Add(Link("Tick all", () => TickAll(true)));
        links.Controls.Add(Link("Tick none", () => TickAll(false)));

        DarkScroll.Apply(_players);
        panel.Controls.Add(_players);
        panel.Controls.Add(top);
        panel.Controls.Add(links);
        return panel;
    }

    private static Label Link(string text, Action click)
    {
        var l = new Label { Text = text, AutoSize = true, ForeColor = Theme.Accent, Font = Theme.Small, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 16, 0) };
        l.Click += (_, _) => click();
        return l;
    }

    private void TickAll(bool on)
    {
        _chosen.Checked = true;
        foreach (var box in _players.Controls.OfType<CheckBox>()) box.Checked = on;
    }

    // Online players, kept up to date while the window is open; ticks survive a refresh.
    private void RefreshPlayers()
    {
        if (IsDisposed) return;
        var online = _core.Monitor.Players.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        _everyone.Text = $"Everyone online ({online.Count})";
        var shown = _players.Controls.OfType<CheckBox>().Select(b => (string)b.Tag!).ToList();
        if (shown.SequenceEqual(online.Select(p => p.SteamId))) return;

        _players.SuspendLayout();
        foreach (Control c in _players.Controls.Cast<Control>().ToList()) c.Dispose();
        _players.Controls.Clear();
        foreach (var p in online)
        {
            var box = new CheckBox { Text = p.Name, Tag = p.SteamId, AutoSize = true, ForeColor = Theme.Text, Cursor = Cursors.Hand, Checked = _ticked.Contains(p.SteamId), Margin = new Padding(0, 3, 0, 3) };
            box.CheckedChanged += (_, _) =>
            {
                if (box.Checked) { _ticked.Add(p.SteamId); _chosen.Checked = true; } else _ticked.Remove(p.SteamId);
                ApplyEnabled();
            };
            Tips.Set(box, p.SteamId);
            _players.Controls.Add(box);
        }
        if (online.Count == 0)
            _players.Controls.Add(new Label { Text = _core.State == ConnState.Connected ? "No one is online right now." : "Connect to a server to see who is online.", ForeColor = Theme.Muted, Font = Theme.Small, AutoSize = true });
        _players.ResumeLayout();
        ApplyEnabled();
    }

    private List<string> TickedOnline() =>
        _players.Controls.OfType<CheckBox>().Where(b => b.Checked).Select(b => (string)b.Tag!).ToList();

    private void ApplyEnabled()
    {
        if (IsDisposed) return;
        var running = _run is not null;
        var connected = _core.State == ConnState.Connected;
        _give.Text = running ? "Stop" : "Give";
        _give.Enabled = running || connected;
        _item.Enabled = _amount.Enabled = _add.Enabled = _kits.Enabled = !running;
        _clear.Enabled = !running && _items.Count > 0;
        _grid.Enabled = !running;
        _everyone.Enabled = _chosen.Enabled = !running;
        foreach (var box in _players.Controls.OfType<CheckBox>()) box.Enabled = !running;
        if (!connected && !running) Say("Connect to a server to give items.", Theme.Muted);
        else if (!running && _status.Text.StartsWith("Connect to")) Say("", Theme.Muted);
    }

    private void Say(string text, Color colour) { _status.Text = text; _status.ForeColor = colour; }

    // ---------------------------------------------------------------- giving

    private async Task GiveOrStopAsync()
    {
        if (_run is not null) { _run.Cancel(); return; } // the button is Stop while giving

        if (_items.Count == 0) { Say("Add at least one item to the list.", Theme.Err); return; }
        var everyone = _everyone.Checked;
        var ids = TickedOnline();
        if (!everyone && ids.Count == 0) { Say("Tick at least one player, or choose everyone online.", Theme.Err); return; }

        var commands = MassGive.Commands(_items, everyone, ids);
        var names = _core.Monitor.Players.Where(p => ids.Contains(p.SteamId)).Select(p => p.Name).ToList();
        var who = everyone ? $"EVERY player on the server ({_core.Monitor.Players.Count} online right now)"
            : names.Count == 1 ? names[0] : $"{ids.Count} players";
        var what = MassGive.Describe(_items);
        var seconds = Math.Max(1, (int)Math.Ceiling(MassGive.Duration(commands.Count).TotalSeconds));
        var question = $"Give {what} to {who}?\n\n{commands.Count:N0} command{(commands.Count == 1 ? "" : "s")} will be sent one after another" +
            (commands.Count > 1 ? $" (about {seconds} second{(seconds == 1 ? "" : "s")})" : "") + ". You can stop part way.";
        if (MessageBox.Show(this, question, "Mass give", MessageBoxButtons.YesNo, everyone ? MessageBoxIcon.Warning : MessageBoxIcon.Question) != DialogResult.Yes) return;
        await SendAsync(commands, what, everyone ? "everyone online" : who);
    }

    /// <summary>Sends the commands one after another until done, stopped or disconnected, and reports how far it got.</summary>
    private async Task SendAsync(List<string> commands, string what, string who)
    {
        _run = new CancellationTokenSource();
        var token = _run.Token;
        ApplyEnabled();
        _core.Log.Add($"Mass give: {what} to {who} ({commands.Count:N0} commands).", LogKind.Info);
        var sent = 0;
        var lost = false;
        try
        {
            foreach (var command in commands)
            {
                if (token.IsCancellationRequested) break;
                if (!_core.Rcon.IsConnected) { lost = true; break; }
                await _core.SendCommandAsync(command, showInConsole: false); // one line in the console for the whole give, not hundreds
                sent++;
                Say($"Giving... {sent:N0} of {commands.Count:N0}", Theme.Text);
                if (sent < commands.Count) await Task.Delay(MassGive.Gap, token);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            _run.Dispose();
            _run = null;
        }

        var done = sent == commands.Count;
        var result = done ? $"Done: sent {sent:N0} command{(sent == 1 ? "" : "s")}. The server's replies are in the console."
            : lost ? $"The connection was lost after {sent:N0} of {commands.Count:N0} commands."
            : $"Stopped after {sent:N0} of {commands.Count:N0} commands.";
        _core.Log.Add("Mass give " + (done ? $"finished: {sent:N0} commands sent." : lost ? $"stopped, connection lost: {sent:N0} of {commands.Count:N0} sent." : $"stopped: {sent:N0} of {commands.Count:N0} sent."), done ? LogKind.Info : LogKind.Warning);
        if (IsDisposed) return;
        Say(result, done ? Theme.Ok : Theme.Warn);
        ApplyEnabled();
    }

#if DEBUG
    /// <summary>Test hook (debug builds only): fills the list, leaves time for a picture, gives to the ticked players and writes the outcome.</summary>
    internal async Task TestDriveAsync(string resultFile)
    {
        MassGive.Add(_items, "wood", 10000);
        MassGive.Add(_items, "stones", 5000);
        MassGive.Add(_items, "rifle.ak", 1);
        RefreshItems();
        MassGive.SaveKit(_core.Settings.GiveKits, "Starter", _items);
        await Task.Delay(7000);
        var ids = TickedOnline();
        await SendAsync(MassGive.Commands(_items, everyone: false, ids), MassGive.Describe(_items), $"{ids.Count} players");
        File.WriteAllText(resultFile, _status.Text);
    }
#endif
}
