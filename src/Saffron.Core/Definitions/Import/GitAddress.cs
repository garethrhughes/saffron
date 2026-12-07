using Saffron.Core.Text;

namespace Saffron.Core.Definitions.Import;

/// <summary>
/// The one kind of Git address Saffron fetches from (feature 0012, section 3): a public <c>https://host[:port]/path</c>, with
/// no user or password, no query or fragment, no whitespace, control or hidden character, at most 2,048 characters. SSH,
/// <c>git@</c>, <c>file://</c>, <c>ext::</c>, <c>http://</c>, a local path and anything else are refused before git runs.
/// </summary>
public static class GitAddress
{
    public const int MostLength = 2048;

    private const string Https = "https://";

    /// <summary>The address to give git, as typed less the spaces around it; null when it is not one Saffron fetches from.</summary>
    public static string? Check(string? typed)
    {
        string address = (typed ?? string.Empty).Trim();
        if (address.Length is 0 or > MostLength || !address.StartsWith(Https, StringComparison.Ordinal) || address.Length == Https.Length || address[Https.Length] == '/'
            || address.Any(character => char.IsWhiteSpace(character) || char.IsControl(character))
            || !string.Equals(HiddenCharacters.Replace(address), address, StringComparison.Ordinal)
            || address.Contains('\\', StringComparison.Ordinal) || address.Contains('%', StringComparison.Ordinal))
        {
            return null;
        }

        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host)
            || uri.UserInfo.Length > 0 || address.IndexOf('@', Https.Length) >= 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0
            || address.Contains('?', StringComparison.Ordinal) || address.Contains('#', StringComparison.Ordinal)
            || uri.AbsolutePath.Length <= 1 || RawPath(address).Split('/').Any(part => part is "." or ".."))
        {
            return null;
        }

        return address;
    }

    /// <summary>
    /// The path as typed, from the first <c>/</c> after the host: <see cref="Uri.AbsolutePath"/> has already collapsed
    /// <c>.</c> and <c>..</c>, so a dot segment is looked for here (review 0001, 3e step 2 n-1).
    /// </summary>
    private static string RawPath(string address)
    {
        int slash = address.IndexOf('/', Https.Length);
        return slash < 0 ? string.Empty : address[slash..];
    }

    /// <summary>The address as the page shows it: without <c>https://</c>.</summary>
    public static string Shown(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return address.StartsWith(Https, StringComparison.Ordinal) ? address[Https.Length..] : address;
    }
}
