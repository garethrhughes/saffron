using Saffron.Core.Providers;
using Saffron.Core.Threads;

namespace Saffron.Engine.Testing;

/// <summary>Reading what a turn was sent with Saffron's preamble (feature 0016, AC-14) taken off.</summary>
public static class TurnRequestMessages
{
    /// <summary>
    /// The message after Saffron's preamble and its separator. Throws when the message does not begin with the preamble, so
    /// a test that reads past it also holds that it was there; a reply asked for again in the same turn carries none, and is
    /// read from <see cref="TurnRequest.UserMessage"/>.
    /// </summary>
    public static string AfterPreamble(this TurnRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string sent = request.UserMessage;
        int end = sent.IndexOf(SaffronPreamble.Separator, StringComparison.Ordinal);
        if (!sent.StartsWith(SaffronPreamble.Heading, StringComparison.Ordinal) || end < 0)
        {
            throw new InvalidOperationException("The turn's message does not begin with Saffron's preamble.");
        }

        return sent[(end + SaffronPreamble.Separator.Length)..];
    }
}
