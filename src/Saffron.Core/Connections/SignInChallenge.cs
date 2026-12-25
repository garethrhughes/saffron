namespace Saffron.Core.Connections;

/// <summary>
/// What a web server's 401 or 403 says of a sign-in, from its <c>WWW-Authenticate</c> headers (feature 0043, AC-2, AC-5, AC-15; RFC 6750, 3; RFC 9728, 5.1). It is
/// the server's text: never logged, and nothing of it is shown but the scopes.
/// </summary>
/// <param name="ResourceMetadata">Where it says its details are, as written; null when it doesn't.</param>
/// <param name="Scopes">What it wants to be allowed, in its order.</param>
/// <param name="WantsMore">The access it was sent isn't enough for this (<c>insufficient_scope</c>).</param>
/// <param name="IsReadable">False when it says one thing twice, or more than Saffron reads: then nothing of it is used.</param>
public sealed record SignInChallenge(string? ResourceMetadata, IReadOnlyList<string> Scopes, bool WantsMore, bool IsReadable = true)
{
    private const string Bearer = "Bearer";
    private const string InsufficientScope = "insufficient_scope";

    private static SignInChallenge Unreadable { get; } = new(null, [], WantsMore: false, IsReadable: false);

    /// <summary>What <paramref name="headers"/> ask for; null when none asks for a <c>Bearer</c> token, which is the only kind a sign-in here gives.</summary>
    public static SignInChallenge? Read(IEnumerable<string> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        Dictionary<string, string> said = new(StringComparer.OrdinalIgnoreCase);
        bool asks = false;
        foreach (string header in headers)
        {
            Reader reader = new(header);
            while (reader.Next() is Part part)
            {
                bool isBearer = string.Equals(part.Scheme, Bearer, StringComparison.OrdinalIgnoreCase);
                asks |= isBearer;
                if (isBearer && part.Name is string name && !said.TryAdd(name, part.Value!))
                {
                    return Unreadable;
                }
            }

            // What comes after a mistake isn't known, so what was before it isn't believed either.
            if (reader.HasMistake && asks)
            {
                return Unreadable;
            }
        }

        if (!asks)
        {
            return null;
        }

        return SignInDocuments.ScopesIn(said.GetValueOrDefault("scope")) is IReadOnlyList<string> scopes && said.GetValueOrDefault("resource_metadata") is null or { Length: > 0 and <= WebAddress.MostLength }
            ? new SignInChallenge(said.GetValueOrDefault("resource_metadata"), scopes, string.Equals(said.GetValueOrDefault("error"), InsufficientScope, StringComparison.Ordinal))
            : Unreadable;
    }

    public override string ToString() => nameof(SignInChallenge);

    /// <param name="Name">Null for the scheme by itself.</param>
    private sealed record Part(string Scheme, string? Name, string? Value);

    /// <summary>The challenges of one header, one part after another (RFC 9110, 11.6.1): a scheme, then its parameters, parted by commas as the challenges are.</summary>
    private sealed class Reader(string text)
    {
        private const string TokenMarks = "!#$%&'*+-.^_`|~";
        private int _at;
        private string? _scheme;

        public bool HasMistake { get; private set; }

        public Part? Next()
        {
            Skip(also: ',');
            if (_at == text.Length)
            {
                return null;
            }

            string token = Token();
            if (token.Length == 0)
            {
                return Mistake();
            }

            int after = _at;
            Skip();
            if (_at == text.Length || text[_at] != '=')
            {
                // A scheme: the end, a comma or its first parameter comes next.
                if (_at < text.Length && text[_at] != ',' && _at == after)
                {
                    return Mistake();
                }

                _scheme = token;
                PassToken68();
                return new Part(token, null, null);
            }

            if (_scheme is null)
            {
                return Mistake();
            }

            _at++;
            Skip();
            string? value = _at < text.Length && text[_at] == '"' ? Quoted() : Plain();
            Skip();
            return value is null || (_at < text.Length && text[_at] != ',') ? Mistake() : new Part(_scheme, token, value);
        }

        private Part? Mistake()
        {
            HasMistake = true;
            _at = text.Length;
            return null;
        }

        private void Skip(char also = ' ')
        {
            while (_at < text.Length && (text[_at] is ' ' or '\t' || text[_at] == also))
            {
                _at++;
            }
        }

        private string Token()
        {
            int from = _at;
            while (_at < text.Length && (char.IsAsciiLetterOrDigit(text[_at]) || TokenMarks.Contains(text[_at], StringComparison.Ordinal)))
            {
                _at++;
            }

            return text[from.._at];
        }

        /// <summary>Some schemes have one word with no name in place of parameters, which can end in equals signs: it is passed over.</summary>
        private void PassToken68()
        {
            int from = _at;
            while (_at < text.Length && (char.IsAsciiLetterOrDigit(text[_at]) || "-._~+/".Contains(text[_at], StringComparison.Ordinal)))
            {
                _at++;
            }

            bool isWord = _at > from;
            while (isWord && _at < text.Length && text[_at] == '=')
            {
                _at++;
            }

            Skip();
            if (!isWord || (_at < text.Length && text[_at] != ','))
            {
                _at = from;
            }
        }

        /// <summary>Some servers leave the quotation marks off an address or a scope, though they belong there: it ends at a comma or a space all the same.</summary>
        private string? Plain()
        {
            int from = _at;
            while (_at < text.Length && text[_at] is not (' ' or '\t' or ',' or '"'))
            {
                _at++;
            }

            return _at > from ? text[from.._at] : null;
        }

        private string? Quoted()
        {
            System.Text.StringBuilder value = new();
            for (_at++; _at < text.Length; _at++)
            {
                if (text[_at] == '"')
                {
                    _at++;
                    return value.ToString();
                }

                if (text[_at] == '\\' && ++_at == text.Length)
                {
                    return null;
                }

                value.Append(text[_at]);
            }

            return null;
        }
    }
}
