using System.Drawing;

namespace Bunker;

/// <summary>The watch list: players you want to be told about the moment they join any of your servers.</summary>
public static class WatchList
{
    public static bool Contains(AppSettings s, string steamId) => s.WatchList.Any(w => w.SteamId == steamId);

    /// <summary>Adds or removes a player. Returns true if they are on the list afterwards.</summary>
    public static bool Toggle(Core core, string steamId, string name)
    {
        var s = core.Settings;
        var on = !Contains(s, steamId);
        if (on) s.WatchList.Add(new WatchEntry { SteamId = steamId, Name = name, AddedUtc = DateTime.UtcNow });
        else s.WatchList.RemoveAll(w => w.SteamId == steamId);
        s.Save();
        core.RaiseWatchListChanged();
        return on;
    }
}

/// <summary>
/// A player's recent combat log, from the server's own <c>combatlog</c> command: who hit whom, with what, where and from how far. Useful for
/// checking a report of cheating. The server hides the last few seconds (server.combatlogdelay).
/// </summary>
public sealed class CombatLogForm : Form
{
    private readonly Core _core;
    private readonly PlayerTarget _player;
    private readonly DarkGrid _grid = new();
    private readonly Label _status = new() { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button _refresh = Theme.GhostButton("Refresh");
    private string _raw = "";

    public CombatLogForm(Core core, PlayerTarget player)
    {
        _core = core;
        _player = player;
        Theme.Apply(this);
        Text = $"Combat log: {player.Name}";
        Size = new Size(1040, 560);
        MinimumSize = new Size(760, 360);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Padding = new Padding(16, 12, 16, 12);

        foreach (var (title, weight) in new[] { ("When", 60), ("Attacker", 120), ("Target", 120), ("Weapon", 110), ("Ammo", 90), ("Hit", 70), ("Distance", 65), ("Health", 80), ("Info", 110) })
            _grid.Columns[_grid.Columns.Add(title, title)].FillWeight = weight;
        _grid.Dock = DockStyle.Fill;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;

        var bar = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = Theme.Bg, Padding = new Padding(0, 8, 0, 0) };
        var copy = Theme.GhostButton("Copy raw");
        var close = Theme.GhostButton("Close");
        foreach (var b in new[] { close, copy, _refresh }) { b.Dock = DockStyle.Right; b.Width = 110; bar.Controls.Add(b); bar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8, BackColor = Theme.Bg }); }
        bar.Controls.Add(_status);
        close.Click += (_, _) => Close();
        copy.Click += (_, _) => { if (_raw.Length > 0) try { Clipboard.SetText(_raw); } catch { } };
        _refresh.Click += async (_, _) => await LoadAsync();
        CancelButton = close;

        Controls.Add(_grid);
        Controls.Add(bar);
        Shown += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_core.State != ConnState.Connected) { _status.Text = "Connect to a server to see the combat log."; return; }
        _refresh.Enabled = false;
        _status.Text = "Asking the server...";
        _status.ForeColor = Theme.Muted;
        try { _raw = await _core.Rcon.QueryAsync($"combatlog \"{_player.SteamId}\"", 8000); }
        catch (Exception e) { _raw = ""; _status.Text = "Could not get the combat log: " + e.Message; _status.ForeColor = Theme.Err; _refresh.Enabled = true; return; }
        if (IsDisposed) return;
        _refresh.Enabled = true;
        _grid.Rows.Clear();
        var hits = CombatLog.Parse(_raw);
        if (hits is null) { _status.Text = "The server answered: " + CustomWidgetView.CleanReply(_raw).Trim(); _status.ForeColor = Theme.Warn; return; }
        if (hits.Count == 0) { _status.Text = $"{_player.Name} has no recent combat. The server hides the last few seconds."; return; }
        foreach (var h in Enumerable.Reverse(hits)) // newest first
        {
            var i = _grid.Rows.Add(h.SecondsAgo is { } s ? Ago(s) : "", h.Attacker, h.Target, h.Weapon, h.Ammo, h.Area, h.Distance, $"{h.OldHp} → {h.NewHp}", h.Info);
            if (h.Headshot) _grid.Rows[i].Cells[5].Style.ForeColor = Theme.Warn;
            if (h.AttackerId == _player.SteamId) _grid.Rows[i].Cells[1].Style.Font = Theme.Semibold;
            if (h.TargetId == _player.SteamId) _grid.Rows[i].Cells[2].Style.Font = Theme.Semibold;
        }
        var heads = hits.Count(h => h.Headshot && h.AttackerId == _player.SteamId);
        var dealt = hits.Count(h => h.AttackerId == _player.SteamId);
        _status.Text = $"{hits.Count} hit{(hits.Count == 1 ? "" : "s")}, newest first. {_player.Name} hit others {dealt} time{(dealt == 1 ? "" : "s")}" +
            (dealt > 0 ? $", {heads} to the head." : ".");
    }

    private static string Ago(double seconds) => seconds < 90 ? $"{seconds:0}s ago" : seconds < 5400 ? $"{seconds / 60:0}m ago" : $"{seconds / 3600:0.0}h ago";

    public static void Open(Core core, PlayerTarget player, IWin32Window? owner)
    {
        var form = new CombatLogForm(core, player);
        form.FormClosed += (_, _) => form.Dispose();
        form.Show(owner);
    }
}
