using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Saffron.Contracts.Shells;

namespace Saffron.Platform.Linux.Terminal;

/// <summary>
/// Reads text from a clipboard, whose owner is another program: it can be slow, never end, or have more than Saffron's memory. So the reading can be given up, and stops where no paste is taken any more.
/// GirCore 0.8.1's own has neither: it can't be cancelled, and GTK takes in all there is. GTK's main thread only.
/// </summary>
internal sealed partial class ClipboardText
{
    /// <summary>One character of a text that is a character too long has three bytes at most, so what is cut off here is still refused as too long.</summary>
    internal const int MostBytes = (ShellLimits.MostPasteCharacters * 3) + 1;

    private const string Gtk4 = "libgtk-4.so.1";
    private const string GioLibrary = "libgio-2.0.so.0";
    private const string GLibLibrary = "libglib-2.0.so.0";
    private const string GObjectLibrary = "libgobject-2.0.so.0";
    private const int AtOnce = 64 * 1024;

    private readonly TaskCompletionSource<string?> _done = new();
    private readonly ArrayBufferWriter<byte> _bytes = new();
    private readonly nint _cancellable = g_cancellable_new();
    private readonly int _most;
    private nint _stream;

    private ClipboardText(int most) => _most = most;

    /// <summary>The text, or null when there is none.</summary>
    /// <exception cref="OperationCanceledException">It was given up.</exception>
    public static Task<string?> ReadAsync(Gdk.Clipboard clipboard, CancellationToken cancellationToken) => Begin(clipboard.Handle.DangerousGetHandle(), MostBytes, cancellationToken);

    /// <summary>As <see cref="ReadAsync"/>, from a stream, which it takes over.</summary>
    internal static Task<string?> ReadStreamAsync(nint stream, int most, CancellationToken cancellationToken)
    {
        ClipboardText reading = new(most) { _stream = stream };
        return reading.RunAsync(reading.ReadOn, cancellationToken);
    }

    private static Task<string?> Begin(nint clipboard, int most, CancellationToken cancellationToken)
    {
        ClipboardText reading = new(most);
        return reading.RunAsync(() => reading.Open(clipboard), cancellationToken);
    }

    private unsafe void Open(nint clipboard)
    {
        fixed (byte* unicode = "text/plain;charset=utf-8"u8, plain = "text/plain"u8)
        {
            byte** types = stackalloc byte*[3];
            types[0] = unicode;
            types[1] = plain;
            types[2] = null;
            gdk_clipboard_read_async(clipboard, types, 0, _cancellable, &OnOpened, Held());
        }
    }

    private async Task<string?> RunAsync(Action begin, CancellationToken cancellationToken)
    {
        CancellationTokenRegistration registration = cancellationToken.Register(() => g_cancellable_cancel(_cancellable));
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            begin();
            string? text = await _done.Task.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return text;
        }
        finally
        {
            // After the last callback, nothing of GLib's is under way; and first of all a cancel that is, on another thread, ends, and no other can begin.
            await registration.DisposeAsync().ConfigureAwait(false);
            g_object_unref(_cancellable);
        }
    }

    // GLib has it until its callback: it always calls once.
    private nint Held() => GCHandle.ToIntPtr(GCHandle.Alloc(this));

    private static ClipboardText Taken(nint data)
    {
        GCHandle handle = GCHandle.FromIntPtr(data);
        ClipboardText reading = (ClipboardText)handle.Target!;
        handle.Free();
        return reading;
    }

    private unsafe void ReadOn() => g_input_stream_read_bytes_async(_stream, (nuint)Math.Min(AtOnce, _most - _bytes.WrittenCount), 0, _cancellable, &OnRead, Held());

    private void End(bool isRead)
    {
        if (_stream != 0)
        {
            g_object_unref(_stream);
            _stream = 0;
        }

        _done.TrySetResult(isRead ? Encoding.UTF8.GetString(_bytes.WrittenSpan) : null);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnOpened(nint clipboard, nint result, nint data)
    {
        ClipboardText reading = Taken(data);
        byte* type;
        nint error = 0;
        reading._stream = gdk_clipboard_read_finish(clipboard, result, &type, &error);
        if (error != 0)
        {
            // Its text is not Saffron's to pass on; most often there is no text in the clipboard.
            g_error_free(error);
        }

        if (reading._stream == 0)
        {
            reading.End(false);
        }
        else
        {
            reading.ReadOn();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnRead(nint stream, nint result, nint data)
    {
        ClipboardText reading = Taken(data);
        nint error = 0;
        nint bytes = g_input_stream_read_bytes_finish(stream, result, &error);
        if (bytes == 0)
        {
            g_error_free(error);
            reading.End(false);
            return;
        }

        nuint size;
        byte* first = g_bytes_get_data(bytes, &size);
        reading._bytes.Write(new ReadOnlySpan<byte>(first, (int)size));
        g_bytes_unref(bytes);
        if (size == 0 || reading._bytes.WrittenCount >= reading._most)
        {
            reading.End(true);
        }
        else
        {
            reading.ReadOn();
        }
    }

    [LibraryImport(Gtk4)]
    private static unsafe partial void gdk_clipboard_read_async(nint clipboard, byte** types, int priority, nint cancellable, delegate* unmanaged[Cdecl]<nint, nint, nint, void> done, nint data);

    [LibraryImport(Gtk4)]
    private static unsafe partial nint gdk_clipboard_read_finish(nint clipboard, nint result, byte** type, nint* error);

    [LibraryImport(GioLibrary)]
    private static partial nint g_cancellable_new();

    [LibraryImport(GioLibrary)]
    private static partial void g_cancellable_cancel(nint cancellable);

    [LibraryImport(GioLibrary)]
    private static unsafe partial void g_input_stream_read_bytes_async(nint stream, nuint count, int priority, nint cancellable, delegate* unmanaged[Cdecl]<nint, nint, nint, void> done, nint data);

    [LibraryImport(GioLibrary)]
    private static unsafe partial nint g_input_stream_read_bytes_finish(nint stream, nint result, nint* error);

    [LibraryImport(GLibLibrary)]
    private static unsafe partial byte* g_bytes_get_data(nint bytes, nuint* size);

    [LibraryImport(GLibLibrary)]
    private static partial void g_bytes_unref(nint bytes);

    [LibraryImport(GLibLibrary)]
    private static partial void g_error_free(nint error);

    [LibraryImport(GObjectLibrary)]
    private static partial void g_object_unref(nint instance);
}
