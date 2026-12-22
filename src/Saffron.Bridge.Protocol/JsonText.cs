using System.Buffers;
using System.Text.Json;

namespace Saffron.Bridge.Protocol;

/// <summary>What JSON lets through and text does not (issue #59).</summary>
public static class JsonText
{
    /// <summary>
    /// False when a string or a key anywhere in <paramref name="value"/> holds half a surrogate pair, such as an emoji cut in two.
    /// The JSON reader accepts it, but its text cannot be read, nor written into a frame or a message: each throws
    /// <see cref="InvalidOperationException"/>. Decided by writing the value, as sending it on would.
    /// </summary>
    public static bool IsReadable(JsonElement value)
    {
        using Utf8JsonWriter writer = new(new ArrayBufferWriter<byte>());
        try
        {
            value.WriteTo(writer);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
