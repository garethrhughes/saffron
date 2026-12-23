using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Saffron.Core.Connections;

/// <summary>One opaque text for several, the same only when each of them is.</summary>
public static class Digest
{
    public static string Of(IEnumerable<string> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[sizeof(int)];
        foreach (string text in texts)
        {
            // Each with its length before it, so no two lists read as the same bytes.
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
            hash.AppendData(length);
            hash.AppendData(bytes);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
