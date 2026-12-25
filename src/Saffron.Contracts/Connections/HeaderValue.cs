using Saffron.Contracts.Common;

namespace Saffron.Contracts.Connections;

/// <summary>What will be sent of a value typed for a web server's header, for the page to say before it is kept (feature 0042, AC-16).</summary>
public enum HeaderValueForm
{
    /// <summary>As it was typed.</summary>
    AsTyped,

    /// <summary><c>Bearer</c>, a space, and the key.</summary>
    Bearer,
}

/// <summary>
/// The value of a web server's header (feature 0042, AC-5 and AC-16): what one can be, and what a typed one for <c>Authorization</c> becomes. Never logged,
/// and no reason repeats anything of it.
/// </summary>
public static class HeaderValue
{
    /// <summary>The most characters. Servers commonly refuse 8 KB of headers all together.</summary>
    public const int MostCharacters = 8 * 1024;

    private const string BearerLead = "Bearer ";
    private const string Heading = ConnectionHeaderNames.Authorization + ":";

    /// <summary>Why <paramref name="value"/> can't be one, as a sentence; null when it can.</summary>
    public static string? WhyNot(SecretText value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string text = value.Reveal();
        return text.Length == 0 ? "The value is empty."
            : text.Length > MostCharacters ? "The value is too long."
            : text.Any(character => character is < ' ' or > '~') ? "The value has a line break, or a character that can't be sent in a header."
            : text[0] == ' ' || text[^1] == ' ' ? "The value begins or ends with a space."
            : null;
    }

    /// <summary>
    /// What is kept and sent for what the user typed or pasted. For <c>Authorization</c> a whole pasted line and a <c>Bearer</c> that is there already are
    /// recognised, and a key alone gets one; any other word before the key, such as <c>Basic</c>, stays. For any other header only the space around it goes.
    /// </summary>
    public static (SecretText Value, HeaderValueForm Form) OfTyped(string header, SecretText typed)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(typed);
        string text = typed.Reveal().Trim();
        if (!string.Equals(header, ConnectionHeaderNames.Authorization, StringComparison.OrdinalIgnoreCase))
        {
            return (new SecretText(text), HeaderValueForm.AsTyped);
        }

        if (text.StartsWith(Heading, StringComparison.OrdinalIgnoreCase))
        {
            text = text[Heading.Length..].TrimStart();
        }

        bool hasLead = (text + " ").StartsWith(BearerLead, StringComparison.OrdinalIgnoreCase);
        string key = hasLead ? text[Math.Min(BearerLead.Length, text.Length)..].TrimStart() : text;
        return key.Length == 0 ? (new SecretText(string.Empty), HeaderValueForm.Bearer)
            : hasLead || !key.Contains(' ', StringComparison.Ordinal) ? (new SecretText(BearerLead + key), HeaderValueForm.Bearer)
            : (new SecretText(key), HeaderValueForm.AsTyped);
    }
}
