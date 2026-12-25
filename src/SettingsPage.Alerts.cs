using System.Drawing;
using System.Reflection;
using System.Text.Json.Serialization;

namespace Bunker;

/// <summary>The Alerts tab in Settings: what Bunker tells you about, Discord, and backing up or restoring everything you set up.</summary>
public partial class SettingsPage
{
    private Control BuildAlerts()
    {
        var s = _core.Settings;
        var inner = new Panel { BackColor = Theme.Panel, AutoScroll = true };
        DarkScroll.Apply(inner);
        var flow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Panel, Padding = new Padding(2, 4, 0, 16) };

        Label Note(string text, Color? colour = null, int top = 0) => new()
        {
            Text = text, ForeColor = colour ?? Theme.Muted, Font = Theme.Small, AutoSize = true, MaximumSize = new Size(640, 0), Margin = new Padding(0, top, 0, 0),
        };
        Label Heading(string text) => new() { Text = text, ForeColor = Theme.Accent, Font = new Font("Segoe UI Semibold", 8.5f), AutoSize = true, Margin = new Padding(0, 22, 0, 6) };
        CheckBox Check(string text, bool value, Action<bool> set)
        {
            var c = new CheckBox { Text = text, Checked = value, AutoSize = true, ForeColor = Theme.Text, Cursor = Cursors.Hand, Margin = new Padding(0, 4, 0, 4) };
            c.CheckedChanged += (_, _) => { set(c.Checked); s.Save(); };
            return c;
        }

        flow.Controls.Add(Note("Alerts show as a Windows notification while Bunker is not in front (the tray icon and notifications must be on in General), " +
            "as a line in the console, and in your Discord channel if you set one up below."));

        // ---- the alerts
        flow.Controls.Add(Heading("TELL ME WHEN"));
        flow.Controls.Add(Check("The server restarts (even one Bunker missed while reconnecting)", s.AlertRestart, v => s.AlertRestart = v));
        var fpsRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Panel, Margin = new Padding(0) };
        var fps = new ModernField { Width = 70, Text = s.AlertFpsBelow.ToString() };
        fps.Box.MaxLength = 3;
        fps.Box.KeyPress += (_, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; };
        fps.Box.TextChanged += (_, _) => { if (int.TryParse(fps.Text, out var n) && n is >= 1 and <= 500) { s.AlertFpsBelow = n; s.Save(); } };
        fpsRow.Controls.Add(Check("Server FPS stays below", s.AlertLowFps, v => s.AlertLowFps = v));
        fps.Margin = new Padding(6, 0, 6, 0);
        fpsRow.Controls.Add(fps);
        fpsRow.Controls.Add(new Label { Text = "for 2 minutes", AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, 10, 0, 0) });
        flow.Controls.Add(fpsRow);
        flow.Controls.Add(Check("Many players leave at once (at least 5, and 40% of who was on)", s.AlertPlayerDrop, v => s.AlertPlayerDrop = v));
        flow.Controls.Add(Check("A player on your watch list joins (right-click a player → Add to watch list, or use the Watch list widget)", s.AlertWatchList, v => s.AlertWatchList = v));
        flow.Controls.Add(Check("A player sends an F7 report (they're all kept in the Player reports widget)", s.AlertReports, v => s.AlertReports = v));
        flow.Controls.Add(Check("Anyone joins (a busy server will send a lot of these)", s.NotifyJoins, v => s.NotifyJoins = v));
        flow.Controls.Add(Note("Chat watch-words are set in the Chat monitor widget.", top: 4));

        // ---- Discord
        flow.Controls.Add(Heading("DISCORD"));
        flow.Controls.Add(Note("Post the same alerts to a Discord channel, so your whole admin team sees them. In Discord: channel settings → Integrations → Webhooks → " +
            "New Webhook → Copy Webhook URL, and paste it here. Mentions are switched off, so a player can't make Bunker ping @everyone. The address is encrypted on this PC."));
        var hook = new ModernField { Width = 520, Margin = new Padding(0, 8, 0, 0) };
        hook.Box.PlaceholderText = string.IsNullOrEmpty(s.DiscordWebhookProtected) ? "https://discord.com/api/webhooks/..." : "A webhook is saved. Paste a new one to replace it.";
        hook.Box.UseSystemPasswordChar = false;
        var hookRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Panel, Margin = new Padding(0) };
        var saveHook = Theme.GhostButton("Save");
        var test = Theme.GhostButton("Send a test");
        var forget = Theme.GhostButton("Remove");
        foreach (var b in new[] { saveHook, test, forget }) { b.Height = 36; b.Margin = new Padding(8, 8, 0, 0); }
        hookRow.Controls.AddRange(new Control[] { hook, saveHook, test, forget });
        flow.Controls.Add(hookRow);
        var hookStatus = Note("", top: 6);
        flow.Controls.Add(hookStatus);
        var enabled = Check("Post alerts to Discord", s.DiscordEnabled, v => s.DiscordEnabled = v);
        flow.Controls.Add(enabled);
        flow.Controls.Add(Check("Also post chat messages that contain your watch-words", s.DiscordChatWatch, v => s.DiscordChatWatch = v));

        void ShowHook()
        {
            var saved = !string.IsNullOrEmpty(s.DiscordWebhookProtected);
            enabled.Enabled = saved;
            forget.Enabled = saved;
            if (hookStatus.ForeColor != Theme.Err && hookStatus.ForeColor != Theme.Ok)
                hookStatus.Text = saved ? "A webhook is saved." : "No webhook saved yet.";
        }
        void Say(string text, Color colour) { hookStatus.Text = text; hookStatus.ForeColor = colour; }
        string Typed() => hook.Text.Trim();

        saveHook.Click += (_, _) =>
        {
            if (!DiscordWebhook.IsValid(Typed())) { Say("That is not a Discord webhook address. It starts with https://discord.com/api/webhooks/", Theme.Err); return; }
            s.DiscordWebhookProtected = Secret.Protect(Typed());
            s.DiscordEnabled = true;
            enabled.Checked = true;
            s.Save();
            hook.Text = "";
            hook.Box.PlaceholderText = "A webhook is saved. Paste a new one to replace it.";
            Say("Saved. Alerts will be posted to that channel.", Theme.Ok);
            ShowHook();
        };
        test.Click += async (_, _) =>
        {
            var url = Typed().Length > 0 ? Typed() : Secret.Unprotect(s.DiscordWebhookProtected);
            if (url.Length == 0) { Say("Paste a webhook address first.", Theme.Err); return; }
            test.Enabled = false;
            Say("Sending...", Theme.Muted);
            var problem = await DiscordAlerts.TestAsync(url);
            test.Enabled = true;
            Say(problem ?? "Sent. Check the channel in Discord.", problem is null ? Theme.Ok : Theme.Err);
        };
        forget.Click += (_, _) =>
        {
            s.DiscordWebhookProtected = null;
            s.DiscordEnabled = false;
            enabled.Checked = false;
            s.Save();
            hook.Box.PlaceholderText = "https://discord.com/api/webhooks/...";
            Say("Removed. Nothing will be posted to Discord.", Theme.Muted);
            ShowHook();
        };
        ShowHook();

        // ---- backup
        flow.Controls.Add(Heading("BACK UP AND RESTORE"));
        flow.Controls.Add(Note("Save your servers, shortcuts, schedules, kits, saved messages, watch list, alerts, layout and player notes to a file, and load them on another PC. " +
            "Passwords, the Steam key and the Discord webhook are never put in the file, so each server asks for its password once after restoring."));
        var backupRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Panel, Margin = new Padding(0, 10, 0, 0) };
        var backup = Theme.GhostButton("Back up to a file...");
        var restore = Theme.GhostButton("Restore from a file...");
        foreach (var b in new[] { backup, restore }) { b.Height = 36; b.Width = 190; b.Margin = new Padding(0, 0, 8, 0); }
        backupRow.Controls.AddRange(new Control[] { backup, restore });
        flow.Controls.Add(backupRow);
        var backupStatus = Note("", top: 6);
        flow.Controls.Add(backupStatus);
        backup.Click += (_, _) => BackUp(backupStatus);
        restore.Click += (_, _) => RestoreBackup(backupStatus);

        inner.Controls.Add(flow);
        return Wrap("Alerts", inner);
    }

    private void BackUp(Label status)
    {
        using var dialog = new SaveFileDialog { Filter = "Bunker backup (*.json)|*.json", FileName = $"Bunker backup {DateTime.Now:yyyy-MM-dd}.json" };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
        try
        {
            _core.Tracker.Save(); // the latest notes and times go in too
            File.WriteAllText(dialog.FileName, Backup.Write(_core.Settings, Backup.ReadPlayerFiles(), DateTime.UtcNow));
            status.Text = "Saved to " + dialog.FileName;
            status.ForeColor = Theme.Ok;
        }
        catch (Exception e) { status.Text = "Could not save the backup: " + e.Message; status.ForeColor = Theme.Err; }
    }

    private void RestoreBackup(Label status)
    {
        using var dialog = new OpenFileDialog { Filter = "Bunker backup (*.json)|*.json|All files (*.*)|*.*" };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
        BackupFile? b;
        try { b = new FileInfo(dialog.FileName).Length > 50_000_000 ? null : Backup.Read(File.ReadAllText(dialog.FileName)); }
        catch { b = null; }
        if (b is null) { status.Text = "That file is not a Bunker backup."; status.ForeColor = Theme.Err; return; }

        var question = $"Restore this backup from {b.CreatedUtc.ToLocalTime():d MMMM yyyy, HH:mm}?\n\nIt has {Backup.Describe(b)}.\n\n" +
            "Your settings here are replaced by the ones in the backup. Player notes are added to the ones on this PC. Bunker restarts afterwards.";
        if (MessageBox.Show(FindForm(), question, "Restore backup", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

        try
        {
            _core.Tracker.Save();
            Backup.WritePlayerFiles(b.Players);
            CopySettings(Backup.Restore(_core.Settings, b.Settings), _core.Settings);
            _core.Settings.Save();
        }
        catch (Exception e) { status.Text = "Could not restore: " + e.Message; status.ForeColor = Theme.Err; return; }

        var needPassword = Backup.NeedPassword(_core.Settings);
        MessageBox.Show(FindForm(), "Restored. Bunker will now restart." +
            (needPassword.Count > 0 ? $"\n\n{WatchText.NameList(needPassword.Select(x => x.DisplayName).ToList())} need{(needPassword.Count == 1 ? "s" : "")} the RCON password typing in again (Settings → Servers)." : ""),
            "Restore backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
        Environment.SetEnvironmentVariable("BUNKER_RESTARTING", "1"); // the new copy waits for this one to exit instead of being turned away
        Application.Restart();
    }

    /// <summary>Copies every saved setting onto the settings in use, so nothing written while Bunker closes can put the old ones back.</summary>
    internal static void CopySettings(AppSettings from, AppSettings to)
    {
        foreach (var p in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!p.CanRead || p.SetMethod is not { IsPublic: true } || p.GetCustomAttribute<JsonIgnoreAttribute>() is not null) continue;
            p.SetValue(to, p.GetValue(from));
        }
    }
}
