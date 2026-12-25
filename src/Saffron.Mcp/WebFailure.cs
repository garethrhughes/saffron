using System.Net;
using Saffron.Core.Connections;

namespace Saffron.Mcp;

/// <summary>
/// Why a web server gave no result, as one of Saffron's codes. It never holds what caused it, whose text can have the address in it. The library looks at the
/// status alone: 400 and 404 to its first question mean a server that knows only the older handshake.
/// </summary>
internal sealed class WebFailure(string code, HttpStatusCode? status = null) : HttpRequestException("A web server gave no result.", inner: null, status)
{
    /// <summary>One of <see cref="ConnectionCodes"/>.</summary>
    public string Code { get; } = code;

    /// <summary>The one in <paramref name="failure"/> or in what caused it; null when there is none.</summary>
    public static WebFailure? In(Exception? failure)
    {
        for (Exception? each = failure; each is not null; each = each.InnerException)
        {
            if (each is WebFailure found)
            {
                return found;
            }
        }

        return null;
    }
}
