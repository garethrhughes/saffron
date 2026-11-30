using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Storage;

/// <summary>A payload field that went to a blob: its name, and whether only its first <see cref="BlobStore.CapBytes"/> were kept.</summary>
/// <param name="Hash">The SHA-256 of what was kept, lower-case hex: the file's name and the event's <c>blob_ref</c>.</param>
public sealed record BlobWrite(string Hash, bool Truncated);

/// <summary>
/// Large tool payloads (feature 0002, section 4.3, D-8): a field over 8 KiB of UTF-8 goes to
/// <c>blobs/&lt;threadId&gt;/&lt;sha256&gt;</c>, content addressed within the thread so that deleting the thread's
/// blobs is deleting one folder. Folders 0700, files 0600. Written to a temporary name, flushed, then renamed,
/// so a blob that exists under its hash is whole; an existing hash is not written again. The caller writes the
/// blob before it queues the event that names it. Never logs the hash: it could confirm a guess of the content.
/// </summary>
public sealed partial class BlobStore(IAppPaths paths, ILogger<BlobStore> logger)
{
    /// <summary>A field of this many UTF-8 bytes or fewer stays in the event.</summary>
    public const int InlineLimitBytes = 8 * 1024;

    /// <summary>The most kept of one field; past it the start is kept and the event says the field was cut.</summary>
    public const int CapBytes = 4 * 1024 * 1024;

    private const string TemporarySuffix = ".tmp-";

    /// <summary>Null when <paramref name="text"/> is small enough to stay inline. Throws IOException or UnauthorizedAccessException when it cannot be written.</summary>
    public BlobWrite? WriteIfLarge(string threadId, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (Encoding.UTF8.GetByteCount(text) <= InlineLimitBytes)
        {
            return null;
        }

        byte[] bytes = Encoding.UTF8.GetBytes(text);
        bool truncated = bytes.Length > CapBytes;
        ReadOnlySpan<byte> kept = truncated ? bytes.AsSpan(0, CharacterBoundary(bytes, CapBytes)) : bytes;
        string hash = Convert.ToHexStringLower(SHA256.HashData(kept));

        PrivateFiles.CreateDirectory(paths.BlobRoot);
        string folder = paths.BlobDirectory(threadId);
        PrivateFiles.CreateDirectory(folder);
        string file = Path.Combine(folder, hash);
        if (!File.Exists(file))
        {
            WriteWhole(file, kept);
        }

        BlobWritten(logger, kept.Length, truncated);
        return new BlobWrite(hash, truncated);
    }

    /// <summary>The largest length up to <paramref name="limit"/> that does not end inside a UTF-8 character.</summary>
    private static int CharacterBoundary(byte[] bytes, int limit)
    {
        int length = limit;

        // A continuation byte (10xxxxxx) at the cut means the character it belongs to started before it.
        while (length > 0 && (bytes[length] & 0xC0) == 0x80)
        {
            length--;
        }

        return length;
    }

    private static void WriteWhole(string file, ReadOnlySpan<byte> content)
    {
        string temporary = file + TemporarySuffix + Guid.NewGuid().ToString("N");
        FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = PrivateFiles.FileMode;
        }

        try
        {
            using (FileStream stream = new(temporary, options))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, file, overwrite: false);
        }
        catch (IOException) when (File.Exists(file))
        {
            // The same content arrived twice at once and the other write finished first: what is there is whole.
            File.Delete(temporary);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    [LoggerMessage(EventId = 1041, Level = LogLevel.Debug, Message = "Blob written: {Bytes} bytes, truncated {Truncated}")]
    private static partial void BlobWritten(ILogger logger, int bytes, bool truncated);
}
