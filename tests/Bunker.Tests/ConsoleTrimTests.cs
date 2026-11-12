using System.Drawing;
using System.Windows.Forms;
using Bunker;
using Xunit;

public class ConsoleTrimTests
{
    // A RichTextBox only works on a single-threaded-apartment thread.
    private static void OnSta(Action work)
    {
        Exception? error = null;
        var t = new Thread(() => { try { work(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw new Exception(error.Message, error);
    }

    private static RichTextBox Filled(int lines)
    {
        var box = new RichTextBox { ReadOnly = true, Width = 600, Height = 400 };
        _ = box.Handle;
        for (var i = 0; i < lines; i++)
        {
            box.SelectionStart = box.TextLength;
            box.SelectionColor = Color.Gray;
            box.AppendText("12:00:00  ");
            box.AppendText($"console line number {i} of the usual sort{Environment.NewLine}");
        }
        return box;
    }

    [Fact]
    public void A_read_only_console_box_really_is_trimmed_to_about_half()
    {
        OnSta(() =>
        {
            using var box = Filled(9000);
            var before = box.TextLength;
            Assert.True(before > ConsoleView.MaxChars);

            ConsoleView.TrimOldest(box);

            Assert.InRange(box.TextLength, before / 2 - 200, before / 2 + 200);
            Assert.True(box.ReadOnly, "the box must be read-only again afterwards");
        });
    }

    [Fact]
    public void The_trim_cuts_on_a_line_boundary_and_keeps_the_newest_lines()
    {
        OnSta(() =>
        {
            using var box = Filled(9000);
            ConsoleView.TrimOldest(box);

            var text = box.Text.Replace("\r\n", "\n");
            var start = text[..40];
            Assert.True(start.StartsWith("12:00:00  console line number"), "starts: " + start.Replace("\n", "<LF>").Replace("\r", "<CR>"));
            Assert.EndsWith("console line number 8999 of the usual sort\n", text);
        });
    }
}
