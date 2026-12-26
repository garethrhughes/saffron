using System.Runtime.InteropServices;
using System.Text;
using Saffron.Contracts.Shells;
using Saffron.Platform.Linux.Terminal;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Terminal;

/// <summary>V-10: another program's clipboard is read no further than a paste goes, and not at all once it was given up. Its stream is GLib's own, here from memory.</summary>
public sealed partial class ClipboardTextTests : IDisposable
{
    private readonly nint _loop = g_main_context_new();

    public ClipboardTextTests() => g_main_context_push_thread_default(_loop);

    private string? Read(string text, int most)
    {
        nint stream = StreamOf(Encoding.UTF8.GetBytes(text));
        Task<string?> reading = ClipboardText.ReadStreamAsync(stream, most, TestContext.Current.CancellationToken);
        while (!reading.IsCompleted)
        {
            // Waits for GLib's own thread to answer; the last callback completes the task.
            _ = g_main_context_iteration(_loop, 1);
        }

        return reading.Result;
    }

    [Theory]
    [InlineData("")]
    [InlineData("ls \u00e9\n\ud83d\ude00")]
    public void All_of_a_text_is_read(string text) => Read(text, ClipboardText.MostBytes).ShouldBe(text);

    [Fact]
    public void A_longer_one_than_is_read_at_once_is_read_to_its_end()
    {
        string text = string.Concat(Enumerable.Range(0, 40_000).Select(number => $"{number}\u00e9"));

        Read(text, ClipboardText.MostBytes).ShouldBe(text);
    }

    [Fact]
    public void Reading_stops_where_no_paste_is_taken()
    {
        Read(new string('a', 100_000), 70_000)!.Length.ShouldBe(70_000);

        // What is cut off is refused, whatever its characters are.
        new string('\u4e00', ShellLimits.MostPasteCharacters + 1).Length.ShouldBeGreaterThan(ShellLimits.MostPasteCharacters);
        Read(new string('\u4e00', ShellLimits.MostPasteCharacters + 100), ClipboardText.MostBytes)!.Length.ShouldBeGreaterThan(ShellLimits.MostPasteCharacters);
    }

    [Fact]
    public void One_that_was_given_up_ends()
    {
        using CancellationTokenSource given = new();
        nint stream = StreamOf(new byte[1_000_000]);
        g_object_ref(stream);
        Task<string?> reading = ClipboardText.ReadStreamAsync(stream, ClipboardText.MostBytes, given.Token);
        given.Cancel();
        while (!reading.IsCompleted)
        {
            _ = g_main_context_iteration(_loop, 1);
        }

        reading.IsCanceled.ShouldBeTrue();

        // Not only is the text thrown away: no more of it was asked for than the piece that was under way.
        long read = g_seekable_tell(stream);
        g_object_unref(stream);
        read.ShouldBeLessThan(100_000);
    }

    private static nint StreamOf(byte[] bytes)
    {
        nint copy = g_bytes_new(bytes, (nuint)bytes.Length);
        nint stream = g_memory_input_stream_new_from_bytes(copy);
        g_bytes_unref(copy);
        return stream;
    }

    public void Dispose()
    {
        g_main_context_pop_thread_default(_loop);
        g_main_context_unref(_loop);
    }

    [LibraryImport("libglib-2.0.so.0")]
    private static partial nint g_main_context_new();

    [LibraryImport("libglib-2.0.so.0")]
    private static partial void g_main_context_push_thread_default(nint context);

    [LibraryImport("libglib-2.0.so.0")]
    private static partial void g_main_context_pop_thread_default(nint context);

    [LibraryImport("libglib-2.0.so.0")]
    private static partial void g_main_context_unref(nint context);

    [LibraryImport("libglib-2.0.so.0")]
    private static partial int g_main_context_iteration(nint context, int mayBlock);

    [LibraryImport("libglib-2.0.so.0")]
    private static partial nint g_bytes_new(byte[] data, nuint size);

    [LibraryImport("libglib-2.0.so.0")]
    private static partial void g_bytes_unref(nint bytes);

    [LibraryImport("libgobject-2.0.so.0")]
    private static partial nint g_object_ref(nint instance);

    [LibraryImport("libgobject-2.0.so.0")]
    private static partial void g_object_unref(nint instance);

    [LibraryImport("libgio-2.0.so.0")]
    private static partial long g_seekable_tell(nint seekable);

    [LibraryImport("libgio-2.0.so.0")]
    private static partial nint g_memory_input_stream_new_from_bytes(nint bytes);
}
