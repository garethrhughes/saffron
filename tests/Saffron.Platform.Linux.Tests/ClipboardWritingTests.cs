using System.Text;
using Saffron.Platform.Linux.Tests.Notifications;
using Saffron.Platform.Linux.Windowing;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// GTK 4.22 gives another program a string through a character filter, and with a large one waits for itself on the main thread for ever: the app hung as the clipboard was read.
/// A text that is there as bytes goes by no filter. Only on a display of the tests' own.
/// </summary>
[Collection(nameof(GLibMainContext))]
public sealed class ClipboardWritingTests
{
    private const string Clipboard = "CLIPBOARD";
    private const string Primary = "PRIMARY";

    // More than one request of X's holds, some 256 KB.
    private const int Large = 400_000;

    // The hang can't be undone or waited out, and nothing tells of it: only then does this pass.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    public ClipboardWritingTests() => Assert.SkipUnless(Environment.GetEnvironmentVariable("SAFFRON_PRIVATE_DISPLAY") == "1" && GtkLibrary.HasDisplay, "Not on a display of the tests' own.");

    [Theory]
    [InlineData(Clipboard)]
    [InlineData(Primary)]
    public void A_text_is_there_as_bytes_and_as_a_string_for_the_apps_own_fields(string selection)
    {
        Write(selection, "words");

        Gdk.ContentFormats offered = Of(selection).GetContent()!.RefFormats();
        offered.ContainMimeType("text/plain;charset=utf-8").ShouldBeTrue();
        offered.ContainMimeType("text/plain").ShouldBeTrue();
        offered.ContainGtype(GObject.Type.String).ShouldBeTrue();
    }

    /// <summary>A blank line of a command's output, for one.</summary>
    [Theory]
    [InlineData(Clipboard)]
    [InlineData(Primary)]
    public async Task An_empty_text_takes_the_place_of_what_was_there(string selection)
    {
        Write(selection, "words");

        Write(selection, string.Empty);

        (await InTurnsAsync(Of(selection).ReadTextAsync())).ShouldBe(string.Empty);
    }

    [Theory]
    [InlineData(Clipboard)]
    [InlineData(Primary)]
    public async Task The_app_reads_a_large_text_back(string selection)
    {
        string text = LargeText();
        Write(selection, text);
        Collect();

        (await InTurnsAsync(Of(selection).ReadTextAsync())).ShouldBe(text);
    }

    [Theory]
    [InlineData(Clipboard, "UTF8_STRING")]
    [InlineData(Clipboard, "text/plain;charset=utf-8")]
    [InlineData(Clipboard, "STRING")]
    [InlineData(Primary, "UTF8_STRING")]
    [InlineData(Primary, "STRING")]
    public async Task Another_program_reads_all_of_a_large_text(string selection, string kind)
    {
        string text = kind == "STRING" ? new string('a', Large) : LargeText();
        Write(selection, text);
        Collect();

        using CancellationTokenSource read = new();
        _ = Task.Delay(Patience, read.Token).ContinueWith(
            static _ => Environment.FailFast("GTK's main thread hung as another program read the clipboard."), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        byte[]? got;
        try
        {
            got = await InTurnsAsync(Task.Run(() => AnotherProgram.Read(selection, kind)));
        }
        finally
        {
            // Also when the reading itself fails: that is no hang.
            await read.CancelAsync();
        }

        // GTK ends a STRING with a zero.
        Encoding.UTF8.GetString(got!).TrimEnd('\0').ShouldBe(text);
    }

    // Three bytes a letter here and there: a piece may end within one.
    private static string LargeText() => string.Concat(Enumerable.Repeat("a line with \u00E9 and \u4E2D in it\n", Large / 25));

    private static Gdk.Clipboard Of(string selection) => selection == Primary ? Gdk.Display.GetDefault()!.GetPrimaryClipboard() : Gdk.Display.GetDefault()!.GetClipboard();

    private static void Write(string selection, string text)
    {
        if (selection == Primary)
        {
            new Gtk4PrimarySelection().Take(text);
        }
        else
        {
            new Gtk4Clipboard().SetText(text);
        }
    }

    // What the clipboard has must not hang on what .NET still holds of it.
    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    // GTK answers in turns of the main loop, which nothing else runs here.
    private static async Task<T> InTurnsAsync<T>(Task<T> task)
    {
        GLib.MainContext context = GLib.MainContext.Default();
        _ = task.ContinueWith(_ => context.Wakeup(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        while (!task.IsCompleted)
        {
            context.Iteration(mayBlock: true);
        }

        return await task;
    }
}
