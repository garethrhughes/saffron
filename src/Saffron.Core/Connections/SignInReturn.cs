using System.Security.Cryptography;
using System.Text;
using Saffron.Contracts.Common;

namespace Saffron.Core.Connections;

/// <summary>What the browser came back with. Exactly one of the two.</summary>
/// <param name="Code">What the service gives an access for.</param>
/// <param name="Problem">One of <see cref="SignInCodes"/>.</param>
public sealed record SignInAnswer(SecretText? Code, string? Problem)
{
    public override string ToString() => nameof(SignInAnswer);
}

/// <summary>What one sign-in's answer has to be (feature 0043, AC-12 and AC-14).</summary>
/// <param name="path">Where it has to come.</param>
/// <param name="issuer">The service that was asked, as its details have it.</param>
/// <param name="namesItself">Its details say that it names itself in its answers.</param>
public sealed class SignInReturn(string path, SecretText state, string issuer, bool namesItself)
{
    private static readonly string[] Once = ["code", "state", "iss", "error"];

    /// <summary>
    /// The answer in what was asked for on the port, <paramref name="target"/>: the path, then the <c>state</c>, then who it is from, and only then what it says.
    /// Null for anything that isn't this sign-in's: it changes nothing.
    /// </summary>
    public SignInAnswer? Read(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        int query = target.IndexOf('?', StringComparison.Ordinal);
        if (query < 0 || !IsSame(target[..query], path))
        {
            return null;
        }

        Dictionary<string, string> said = new(StringComparer.Ordinal);
        foreach (string part in target[(query + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int value = part.IndexOf('=', StringComparison.Ordinal);
            string name = SignInRules.Decoded(value < 0 ? part : part[..value]);
            if (Once.Contains(name, StringComparer.Ordinal) && !said.TryAdd(name, value < 0 ? string.Empty : SignInRules.Decoded(part[(value + 1)..])))
            {
                return null;
            }
        }

        if (!IsSame(said.GetValueOrDefault("state") ?? string.Empty, state.Reveal()))
        {
            return null;
        }

        // Nothing it says counts, or is told, before it is known to be from the service that was asked: not its error either (RFC 9207, 2.4).
        if (said.TryGetValue("iss", out string? from) ? !string.Equals(from, issuer, StringComparison.Ordinal) : namesItself)
        {
            return new SignInAnswer(null, SignInCodes.WrongService);
        }

        return said.TryGetValue("error", out string? error) ? new SignInAnswer(null, error == "access_denied" ? SignInCodes.Denied : SignInCodes.ServiceError)
            : said.GetValueOrDefault("code") is { Length: > 0 } code ? new SignInAnswer(new SecretText(code), null)
            : null;
    }

    /// <summary>In a time that says nothing of how much of it is right.</summary>
    private static bool IsSame(string given, string right) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(right));

    public override string ToString() => nameof(SignInReturn);
}
