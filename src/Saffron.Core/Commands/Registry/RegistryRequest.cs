using System.Text;

namespace Saffron.Core.Commands.Registry;

/// <summary>
/// Feature 0025, AC-3: what the proxy makes of one request's head. <see cref="Status"/> is <see cref="Accepted"/> for a
/// <c>CONNECT host:443 HTTP/1.1</c> whose host is on the list (<see cref="Host"/>, canonical); else the status it is refused
/// with: 405 for any other method, 403 for any other port or a host not on the list, 400 for a head that cannot be read
/// plainly (only printable ASCII and tabs, lines ending CRLF). <see cref="Shown"/> is the host as the user's row names it:
/// canonical when it is a name, else as it was asked, cut to <see cref="RegistryHosts.LongestName"/>; null when no host was read.
/// Pure: nothing is resolved here.
/// </summary>
public sealed record RegistryRequest(int Status, string? Host, string? Shown)
{
    /// <summary>The request may go on: its name is resolved and checked next (AC-4).</summary>
    public const int Accepted = 200;

    /// <summary>The request line and headers are capped at this, their empty line included; a longer head is refused (431).</summary>
    public const int MostHeadBytes = 8 * 1024;

    private const string Connect = "CONNECT";
    private const string Version = "HTTP/1.1";
    private const string Port = "443";

    private static readonly byte[] EndOfHead = "\r\n\r\n"u8.ToArray();

    /// <summary>
    /// The length of the head in <paramref name="bytes"/>, its empty line included; -1 while it has not ended. Only bytes from
    /// three before <paramref name="newFrom"/> are searched (infosec L-4): those before were searched when they arrived.
    /// </summary>
    public static int HeadLength(ReadOnlySpan<byte> bytes, int newFrom = 0)
    {
        int from = Math.Clamp(newFrom - (EndOfHead.Length - 1), 0, bytes.Length);
        int at = bytes[from..].IndexOf(EndOfHead);
        return at < 0 ? -1 : from + at + EndOfHead.Length;
    }

    /// <summary>What the proxy makes of <paramref name="head"/>, the request's head up to and with its empty line.</summary>
    public static RegistryRequest Parse(ReadOnlySpan<byte> head, RegistryList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return Parse(head, list.Allows);
    }

    /// <summary>As <see cref="Parse(ReadOnlySpan{byte}, RegistryList)"/>, with <paramref name="allows"/> asked of the canonical host.</summary>
    internal static RegistryRequest Parse(ReadOnlySpan<byte> head, Func<string, bool> allows)
    {
        if (!IsPlain(head))
        {
            return Refused(400);
        }

        string text = Encoding.ASCII.GetString(head);
        string line = text[..text.IndexOf("\r\n", StringComparison.Ordinal)];
        string[] words = line.Split(' ');
        if (words[0] != Connect)
        {
            return Refused(405);
        }

        if (words.Length != 3 || words[2] != Version)
        {
            return Refused(400);
        }

        string target = words[1];
        int colon = target.LastIndexOf(':');
        if (colon <= 0)
        {
            return Refused(400);
        }

        string asked = target[..colon];
        if (target[(colon + 1)..] != Port)
        {
            return new RegistryRequest(403, null, AsShown(asked));
        }

        string? canonical = asked.StartsWith('[') ? null : RegistryHosts.Canonical(asked);
        return canonical is not null && allows(canonical) ? new RegistryRequest(Accepted, canonical, canonical) : new RegistryRequest(403, null, AsShown(asked));
    }

    /// <summary>The host as the row names it: canonical when it is a name, else as asked, cut (the row cleans it again for hidden characters).</summary>
    private static string AsShown(string asked)
    {
        string shown = RegistryHosts.Canonical(asked) ?? asked;
        return shown.Length > RegistryHosts.LongestName ? shown[..RegistryHosts.LongestName] : shown;
    }

    /// <summary>
    /// Only printable ASCII and tabs, each line ending CRLF, no carriage return or line feed alone, and a request line that is
    /// not empty.
    /// </summary>
    private static bool IsPlain(ReadOnlySpan<byte> head)
    {
        if (head.Length < 4 || !head.EndsWith(EndOfHead) || head.StartsWith("\r\n"u8))
        {
            return false;
        }

        for (int index = 0; index < head.Length; index++)
        {
            byte value = head[index];
            if (value == '\r')
            {
                if (index + 1 >= head.Length || head[index + 1] != '\n')
                {
                    return false;
                }

                index++;
                continue;
            }

            if (value == '\n' || (value < ' ' && value != '\t') || value >= 0x7f)
            {
                return false;
            }
        }

        return true;
    }

    private static RegistryRequest Refused(int status) => new(status, null, null);
}
