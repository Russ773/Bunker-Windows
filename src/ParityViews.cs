using System.Drawing;
using System.Globalization;

namespace Bunker;

/// <summary>
/// Every F7 report players send, newest first, with who reported whom, why, and how many times that player has been reported. Right-click
/// or double-click a report to act on the reported player. Reports are kept on this PC, per server.
/// </summary>
public class ReportsView : Panel
{
    private readonly Core _core;
    private readonly DarkGrid _grid = new();
    private readonly CheckBox _feedback = new() { Text = "Show feedback too (bugs, ideas)", AutoSize = true, ForeColor = Theme.Text, Cursor = Cursors.Hand, Margin = new Padding(0, 9, 14, 0) };
    private readonly Label _count = new() { AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small, Margin = new Padding(0, 11, 14, 0) };
    private readonly Button _clear = Theme.GhostButton("Clear list");
    private readonly TextBox _message = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Input, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = Theme.UI, Dock = DockStyle.Fill,
    };

    public ReportsView(Core core)
    {
        _core = core;
        BackColor = Theme.Panel;

        foreach (var (title, weight) in new[] { ("When", 70), ("Reported", 120), ("Type", 60), ("Subject", 200), ("Times", 45), ("By", 110) })
            _grid.Columns[_grid.Columns.Add(title, title)].FillWeight = weight;
        _grid.Dock = DockStyle.Fill;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, BackColor = Theme.Panel, WrapContents = false, Padding = new Padding(0, 4, 0, 0) };
        _clear.Height = 34;
        top.Controls.AddRange(new Control[] { _feedback, _count, _clear });
        Tips.Set(_clear, "Forget every report kept for this server");

        var detail = new Panel { Dock = DockStyle.Bottom, Height = 96, BackColor = Theme.Input, Padding = new Padding(12, 8, 12, 8), Margin = new Padding(0, 8, 0, 0) };
        detail.Controls.Add(_message);

        var hint = new Label
        {
            Text = "Players send these with F7 in the game. You also get a notification for each new report (Settings → Alerts).",
            Dock = DockStyle.Bottom, Height = 26, ForeColor = Theme.Muted, Font = Theme.Small, Padding = new Padding(0, 6, 0, 0),
        };

        Controls.Add(_grid);
        Controls.Add(top);
        Controls.Add(hint);
        Controls.Add(detail);

        _feedback.CheckedChanged += (_, _) => Fill();
        _clear.Click += (_, _) =>
        {
            if (_core.Reports.All.Count == 0) return;
            if (MessageBox.Show(FindForm(), $"Forget all {_core.Reports.All.Count} reports kept for this server?", "Clear reports", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                _core.Reports.Clear();
        };
        _grid.SelectionChanged += (_, _) => _message.Text = Selected() is { } r
            ? $"{r.Summary}{Environment.NewLine}{Environment.NewLine}{(r.Message.Length > 0 ? r.Message : "(no message)")}{Environment.NewLine}{Environment.NewLine}Reported by {r.ReporterName} ({r.ReporterId}) at {r.Time:g}."
            : "Pick a report to read the whole message.";
        _grid.CellMouseDown += (_, e) => { if (e.Button == MouseButtons.Right && e.RowIndex >= 0) { _grid.ClearSelection(); _grid.Rows[e.RowIndex].Selected = true; } };
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && Target() is { } t) PlayerCardForm.Open(_core, t, FindForm()); };
        PlayerMenu.Attach(_grid, _core, Target);

        _core.Reports.Changed += OnChanged;
        Fill();
        HandleCreated += (_, _) => _core.Reports.MarkRead();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _core.Reports.Changed -= OnChanged;
        base.Dispose(disposing);
    }

    private void OnChanged()
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(OnChanged); return; }
        Fill();
        if (Visible) _core.Reports.MarkRead();
    }

    private PlayerReport? Selected() => _grid.SelectedRows.Count == 1 ? _grid.SelectedRows[0].Tag as PlayerReport : null;

    /// <summary>The reported player (or, for feedback, the one who sent it), for the player menu and card.</summary>
    private PlayerTarget? Target() => Selected() is { } r
        ? r.AboutPlayer
            ? new PlayerTarget(r.TargetId, r.TargetName.Length > 0 ? r.TargetName : r.TargetId, null, _core.Tracker.IsOnline(r.TargetId))
            : new PlayerTarget(r.ReporterId, r.ReporterName.Length > 0 ? r.ReporterName : r.ReporterId, null, _core.Tracker.IsOnline(r.ReporterId))
        : null;

    private void Fill()
    {
        var all = _core.Reports.All;
        var shown = all.Where(r => r.AboutPlayer || _feedback.Checked).ToList();
        var counts = all.Where(r => r.AboutPlayer).GroupBy(r => r.TargetId).ToDictionary(g => g.Key, g => g.Count());
        _grid.SuspendLayout();
        _grid.Rows.Clear();
        foreach (var r in shown)
        {
            var times = r.AboutPlayer ? counts.GetValueOrDefault(r.TargetId) : 0;
            var i = _grid.Rows.Add(r.Time.ToString(r.Time.Date == DateTime.Today ? "HH:mm" : "d MMM HH:mm"), r.AboutPlayer ? Or(r.TargetName, r.TargetId) : "(feedback)",
                r.TypeLabel, r.Subject, times > 0 ? times.ToString() : "", Or(r.ReporterName, r.ReporterId));
            _grid.Rows[i].Tag = r;
            if (r.TypeLabel is "cheat" or "abuse") _grid.Rows[i].Cells[2].Style.ForeColor = Theme.Err;
            if (times >= 3) _grid.Rows[i].Cells[4].Style.ForeColor = Theme.Err;
        }
        _grid.ClearSelection();
        _grid.ResumeLayout();
        var feedback = all.Count(r => !r.AboutPlayer);
        _count.Text = all.Count == 0 ? "No reports yet" : $"{all.Count - feedback} report{(all.Count - feedback == 1 ? "" : "s")}" + (feedback > 0 ? $", {feedback} feedback" : "");
        _message.Text = "Pick a report to read the whole message.";
    }

    private static string Or(string a, string b) => string.IsNullOrWhiteSpace(a) ? b : a;
}

/// <summary>Players you want to know about: you get an alert the moment one joins any of your servers, with your note about them.</summary>
public class WatchListView : Panel
{
    private readonly Core _core;
    private readonly DarkGrid _grid = new();
    private readonly ModernField _id = new() { Width = 220 };
    private readonly ModernField _name = new() { Width = 200 };
    private readonly Button _add = Theme.PrimaryButton("Watch");
    private readonly Button _remove = Theme.GhostButton("Remove");
    private readonly CheckBox _alerts = new() { Text = "Tell me when they join", AutoSize = true, ForeColor = Theme.Text, Cursor = Cursors.Hand, Margin = new Padding(14, 9, 0, 0) };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small, Dock = DockStyle.Bottom, Padding = new Padding(0, 6, 0, 0) };

    public WatchListView(Core core)
    {
        _core = core;
        BackColor = Theme.Panel;

        foreach (var (title, weight) in new[] { ("Name", 130), ("Steam ID", 130), ("Status", 70), ("Added", 80), ("Your note", 180) })
            _grid.Columns[_grid.Columns.Add(title, title)].FillWeight = weight;
        _grid.Dock = DockStyle.Fill;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 50, BackColor = Theme.Panel, WrapContents = false, Padding = new Padding(0, 4, 0, 0) };
        _id.Box.PlaceholderText = "Steam ID (17 digits)";
        _name.Box.PlaceholderText = "Name (optional)";
        _id.Box.KeyPress += (_, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; };
        _id.Box.MaxLength = 17;
        _name.Margin = new Padding(8, 0, 0, 0);
        _add.Height = _remove.Height = 36;
        _add.Margin = new Padding(8, 1, 0, 0);
        _remove.Margin = new Padding(8, 1, 0, 0);
        top.Controls.AddRange(new Control[] { _id, _name, _add, _remove, _alerts });
        Tips.Set(_alerts, "Also in Settings → Alerts. Shown as a Windows notification, in the console and on Discord if set up.");

        Controls.Add(_grid);
        Controls.Add(top);
        Controls.Add(_status);

        _alerts.Checked = _core.Settings.AlertWatchList;
        _alerts.CheckedChanged += (_, _) => { _core.Settings.AlertWatchList = _alerts.Checked; _core.Settings.Save(); ShowStatus(); };
        _add.Click += (_, _) => AddTyped();
        _id.Box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddTyped(); } };
        _remove.Click += (_, _) =>
        {
            if (_grid.SelectedRows.Count != 1 || _grid.SelectedRows[0].Tag is not WatchEntry w) return;
            WatchList.Toggle(_core, w.SteamId, w.Name);
        };
        _grid.CellMouseDown += (_, e) => { if (e.Button == MouseButtons.Right && e.RowIndex >= 0) { _grid.ClearSelection(); _grid.Rows[e.RowIndex].Selected = true; } };
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && Target() is { } t) PlayerCardForm.Open(_core, t, FindForm()); };
        PlayerMenu.Attach(_grid, _core, Target);

        _core.WatchListChanged += Fill;
        _core.Tracker.Changed += Fill;
        Fill();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _core.WatchListChanged -= Fill; _core.Tracker.Changed -= Fill; }
        base.Dispose(disposing);
    }

    private PlayerTarget? Target() => _grid.SelectedRows.Count == 1 && _grid.SelectedRows[0].Tag is WatchEntry w
        ? new PlayerTarget(w.SteamId, Name(w), null, _core.Tracker.IsOnline(w.SteamId)) : null;

    private string Name(WatchEntry w) =>
        _core.Tracker.Records.FirstOrDefault(r => r.SteamId == w.SteamId)?.Name is { Length: > 0 } seen ? seen : w.Name.Length > 0 ? w.Name : w.SteamId;

    private void AddTyped()
    {
        var id = _id.Text.Trim();
        if (!SteamLookup.IsSteamId(id)) { Say("Enter a Steam ID: 17 digits starting with 7656.", Theme.Err); return; }
        if (WatchList.Contains(_core.Settings, id)) { Say("That player is already on the watch list.", Theme.Warn); return; }
        WatchList.Toggle(_core, id, _name.Text.Trim());
        _id.Text = _name.Text = "";
        Say("Added. You'll be told when they join.", Theme.Ok);
    }

    private void Say(string text, Color colour) { _status.Text = text; _status.ForeColor = colour; }

    private void ShowStatus()
    {
        if (!_core.Settings.AlertWatchList) Say("Watch list alerts are off, so nothing is shown when these players join.", Theme.Warn);
        else Say(_core.Settings.WatchList.Count == 0 ? "Add a player here, or right-click anyone in Bunker and pick \"Add to watch list\"." : "You'll be told when any of these players join, whichever of your servers you are on.", Theme.Muted);
    }

    private void Fill()
    {
        if (IsDisposed) return;
        var selected = Target()?.SteamId;
        _grid.SuspendLayout();
        _grid.Rows.Clear();
        foreach (var w in _core.Settings.WatchList.OrderBy(Name, StringComparer.OrdinalIgnoreCase))
        {
            var online = _core.Tracker.IsOnline(w.SteamId);
            var note = _core.Tracker.Records.FirstOrDefault(r => r.SteamId == w.SteamId)?.Note ?? "";
            var i = _grid.Rows.Add(Name(w), w.SteamId, online ? "Online" : "", w.AddedUtc == default ? "" : w.AddedUtc.ToLocalTime().ToString("d MMM yyyy"), note);
            _grid.Rows[i].Tag = w;
            if (online) _grid.Rows[i].Cells[2].Style.ForeColor = Theme.Ok;
        }
        _grid.ClearSelection();
        foreach (DataGridViewRow row in _grid.Rows) if ((row.Tag as WatchEntry)?.SteamId == selected) row.Selected = true;
        _grid.ResumeLayout();
        ShowStatus();
    }
}

/// <summary>
/// A countdown to the next wipe: the monthly forced wipe, or your own schedule if it comes sooner, with optional warnings in game chat.
/// Bunker only counts down and warns; your host does the wipe.
/// </summary>
public class WipeView : Panel
{
    private readonly Core _core;
    private readonly Label _countdown = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 22f), ForeColor = Theme.Text, Margin = new Padding(0, 0, 0, 0) };
    private readonly Label _when = new() { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(2, 0, 0, 14) };
    private readonly RadioButton _forced = new() { Text = "Forced wipe only", AutoSize = true, ForeColor = Theme.Text, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 18, 0) };
    private readonly RadioButton _custom = new() { Text = "My own schedule", AutoSize = true, ForeColor = Theme.Text, Cursor = Cursors.Hand };
    private readonly ModernField _date = new() { Width = 140 };
    private readonly ModernField _time = new() { Width = 90 };
    private readonly RadioButton[] _repeat;
    private readonly CheckBox _warn = new() { Text = "Warn players in chat: \"Server wipe in 60 minutes!\", then at 30, 10, 5 and 1 minutes (Bunker must be connected)", AutoSize = true, ForeColor = Theme.Text, Cursor = Cursors.Hand, Margin = new Padding(0, 12, 0, 0) };
    private readonly Button _save = Theme.PrimaryButton("Save");
    private readonly Label _status = new() { AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small, Margin = new Padding(12, 10, 0, 0) };
    private readonly FlowLayoutPanel _customRows = new() { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Panel, Margin = new Padding(0, 8, 0, 0) };
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 20_000 };
    private static readonly (int Days, string Label)[] Repeats = { (0, "Just once"), (7, "Every week"), (14, "Every 2 weeks") };

    public WipeView(Core core)
    {
        _core = core;
        BackColor = Theme.Panel;
        AutoScroll = true;
        DarkScroll.Apply(this);
        _repeat = Repeats.Select(r => new RadioButton { Text = r.Label, AutoSize = true, ForeColor = Theme.Text, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 18, 0) }).ToArray();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Panel, Padding = new Padding(4, 8, 4, 8) };
        flow.Controls.Add(_countdown);
        flow.Controls.Add(_when);
        flow.Controls.Add(new Label { Text = "Every server wipes on the forced wipe, the first Thursday of each month. Add your own if you wipe more often. Bunker only counts down and warns; your host does the wipe.", AutoSize = true, MaximumSize = new Size(620, 0), ForeColor = Theme.Muted, Font = Theme.Small, Margin = new Padding(0, 0, 0, 10) });

        var modes = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Panel, Margin = new Padding(0) };
        modes.Controls.AddRange(new Control[] { _forced, _custom });
        flow.Controls.Add(modes);

        _date.Box.PlaceholderText = "YYYY-MM-DD";
        _time.Box.PlaceholderText = "HH:MM";
        _time.Margin = new Padding(8, 0, 0, 0);
        var dateRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Panel, Margin = new Padding(0) };
        dateRow.Controls.Add(new Label { Text = "Next wipe", AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small, Margin = new Padding(0, 12, 10, 0) });
        dateRow.Controls.AddRange(new Control[] { _date, _time });
        dateRow.Controls.Add(new Label { Text = "your time", AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small, Margin = new Padding(8, 12, 0, 0) });
        var repeatRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Panel, Margin = new Padding(0, 8, 0, 0) };
        repeatRow.Controls.Add(new Label { Text = "Repeat", AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small, Margin = new Padding(0, 2, 10, 0) });
        repeatRow.Controls.AddRange(_repeat);
        _customRows.Controls.AddRange(new Control[] { dateRow, repeatRow });
        flow.Controls.Add(_customRows);
        flow.Controls.Add(_warn);

        var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Panel, Margin = new Padding(0, 14, 0, 0) };
        _save.Height = 36;
        bar.Controls.AddRange(new Control[] { _save, _status });
        flow.Controls.Add(bar);
        Controls.Add(flow);

        _custom.CheckedChanged += (_, _) => _customRows.Enabled = _custom.Checked;
        _save.Click += (_, _) => Save();
        _tick.Tick += (_, _) => ShowCountdown();
        _tick.Start();
        _core.ServerChanged += Load;
        Load();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _tick.Dispose(); _core.ServerChanged -= Load; }
        base.Dispose(disposing);
    }

    private WipePlan? Plan => _core.Settings.ActiveServer is { } s && _core.Settings.WipePlans.TryGetValue(s.Id, out var p) ? p : null;

    private void Load()
    {
        if (IsDisposed) return;
        var plan = Plan ?? new WipePlan();
        _custom.Checked = plan.Mode == WipePlan.Custom;
        _forced.Checked = !_custom.Checked;
        _customRows.Enabled = _custom.Checked;
        var next = WipeMath.NextCustom(plan, DateTime.UtcNow) ?? plan.CustomUtc;
        var local = next?.ToLocalTime() ?? DateTime.Today.AddDays(7).AddHours(19);
        _date.Text = local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _time.Text = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        var r = Array.FindIndex(Repeats, x => x.Days == plan.RepeatDays);
        _repeat[r < 0 ? 0 : r].Checked = true;
        _warn.Checked = plan.WarnPlayers;
        _status.Text = _core.Settings.ActiveServer is null ? "Add a server first: the schedule is kept for each server." : "";
        _save.Enabled = _core.Settings.ActiveServer is not null;
        ShowCountdown();
    }

    private void ShowCountdown()
    {
        var now = DateTime.UtcNow;
        var (when, forced) = WipeMath.Next(Plan, now);
        _countdown.Text = $"{(forced ? "Forced wipe" : "Next wipe")} in {WipeMath.Countdown(when - now)}";
        _when.Text = when.ToLocalTime().ToString("dddd d MMMM, HH:mm") + (forced ? "  (Facepunch's monthly update)" : "");
    }

    private void Save()
    {
        if (_core.Settings.ActiveServer is not { } server) return;
        DateTime? customUtc = Plan?.CustomUtc;
        if (_custom.Checked)
        {
            if (!DateTime.TryParseExact($"{_date.Text.Trim()} {_time.Text.Trim()}", new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-dd H:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var local))
            { _status.Text = "Enter the date as 2027-01-14 and the time as 19:00."; _status.ForeColor = Theme.Err; return; }
            customUtc = local.ToUniversalTime();
            var repeatDays = Repeats[Math.Max(0, Array.FindIndex(_repeat, x => x.Checked))].Days;
            if (customUtc <= DateTime.UtcNow && repeatDays == 0) { _status.Text = "That time has passed. Pick a time in the future, or a repeat."; _status.ForeColor = Theme.Err; return; }
        }
        _core.Settings.WipePlans[server.Id] = new WipePlan
        {
            Mode = _custom.Checked ? WipePlan.Custom : WipePlan.Forced,
            CustomUtc = customUtc,
            RepeatDays = Repeats[Math.Max(0, Array.FindIndex(_repeat, x => x.Checked))].Days,
            WarnPlayers = _warn.Checked,
        };
        _core.Settings.Save();
        _core.RaiseWipeChanged();
        _status.Text = "Saved.";
        _status.ForeColor = Theme.Ok;
        ShowCountdown();
    }
}
