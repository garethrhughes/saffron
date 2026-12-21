using System.Text.RegularExpressions;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>One ref's line of <c>git push --porcelain</c>: its flag, its summary, and the reason in brackets after it, if any.</summary>
/// <param name="Flag"><c>' '</c> fast-forward, <c>'*'</c> new, <c>'='</c> up to date, <c>'!'</c> rejected (and <c>'+'</c>, <c>'-'</c>, never asked for).</param>
internal sealed record PushRefStatus(char Flag, string Summary, string? Reason);

/// <summary>
/// Reads what <c>git push --porcelain</c> said (feature 0035, AC-6), in the C locale: the pushed ref's status line from standard
/// output, and for a failure a fixed code and a reason for the panel. A reason has every URL's user name and password removed and is
/// at most <see cref="PushCodes.MostReasonCharacters"/> characters. Nothing here is logged.
/// </summary>
internal static partial class PushPorcelain
{
    private static readonly string[] AuthWords =
    [
        "Authentication failed", "Permission denied", "could not read Username", "could not read Password", "terminal prompts disabled",
        "Host key verification failed", "returned error: 401", "returned error: 403", "Invalid username or password", "Access denied",
    ];

    private static readonly string[] UnreachableWords =
    [
        "does not appear to be a git repository", "Could not resolve host", "Name or service not known", "Temporary failure in name resolution",
        "Connection refused", "Connection timed out", "Network is unreachable", "No route to host", "Failed to connect", "Connection reset",
        "returned error: 404", "repository not found", "Repository not found", "Could not read from remote repository",
    ];

    /// <summary>The line for <paramref name="refspec"/> (<c>&lt;local&gt;:&lt;remote&gt;</c>, as git prints it), or null when there is none.</summary>
    public static PushRefStatus? Parse(string output, string refspec)
    {
        ArgumentNullException.ThrowIfNull(output);
        foreach (string line in output.Split('\n'))
        {
            string[] fields = line.TrimEnd('\r').Split('\t', 3);
            if (fields.Length < 3 || fields[0].Length != 1 || !string.Equals(fields[1], refspec, StringComparison.Ordinal))
            {
                continue;
            }

            string summary = fields[2];
            int open = summary.IndexOf(" (", StringComparison.Ordinal);
            return open >= 0 && summary.EndsWith(')')
                ? new PushRefStatus(fields[0][0], summary[..open], summary[(open + 2)..^1])
                : new PushRefStatus(fields[0][0], summary, null);
        }

        return null;
    }

    /// <summary>
    /// A failed push's code and reason: from the ref's rejected line when there is one, else from git's standard error, credentials
    /// before reachability (ssh's "Permission denied" is followed by "Could not read from remote repository").
    /// </summary>
    public static GitPushRefused Refusal(PushRefStatus? status, string errorText)
    {
        ArgumentNullException.ThrowIfNull(errorText);
        if (status is { Flag: '!' })
        {
            string code = status.Summary switch
            {
                "[rejected]" => PushCodes.RejectedNonFastForward,
                "[remote rejected]" or "[remote failure]" => PushCodes.RejectedRemote,
                _ => PushCodes.Failed,
            };
            return new GitPushRefused(code, Reason(status.Reason ?? status.Summary));
        }

        // What the remote printed (its hooks' words, each line "remote: …") never chooses the code. A local hook's own lines cannot be
        // told from git's and ssh's, so they are matched too: a pre-push hook that prints "Permission denied" reads as auth_failed.
        string local = string.Join('\n', errorText.Split('\n').Where(line => !line.StartsWith("remote:", StringComparison.Ordinal)));
        string fromError = AuthWords.Any(word => local.Contains(word, StringComparison.Ordinal)) ? PushCodes.AuthFailed
            : UnreachableWords.Any(word => local.Contains(word, StringComparison.Ordinal)) ? PushCodes.Unreachable
            : PushCodes.Failed;
        return new GitPushRefused(fromError, Reason(errorText));
    }

    /// <summary>
    /// One line of <paramref name="text"/> for the panel (the commit's rule: the first <c>fatal:</c> or <c>error:</c> line, else the last
    /// that says anything). Characters that draw as nothing or move text go first, every line break but a line feed among them, so none
    /// can split a URL's user information from its <c>@</c>; then the user name and password of every URL, and any query or fragment
    /// value whose name says it is a token, key, signature, secret or password, are removed; then the line is cut to the bound
    /// (infosec over feature 0035, L-2).
    /// </summary>
    public static string? Reason(string text) => GitTool.ReasonOf(WithoutSecretParameters(WithoutUserInfo(Drawable(text))), PushCodes.MostReasonCharacters);

    /// <summary>Every <c>scheme://user:password@</c> and <c>scheme://user@</c> becomes <c>scheme://</c>, up to the last <c>@</c> before the host.</summary>
    public static string WithoutUserInfo(string text) => UserInfo().Replace(text, "${scheme}");

    /// <summary>Each <c>?</c>, <c>&amp;</c>, <c>#</c> or <c>;</c> parameter whose name holds token, key, sig, secret or password keeps its name and loses its value.</summary>
    public static string WithoutSecretParameters(string text) => SecretParameter().Replace(text, "${name}=" + Hidden);

    /// <summary>What a secret parameter's value becomes.</summary>
    public const string Hidden = "***";

    /// <summary><paramref name="text"/> without control characters (a line feed kept) and format characters.</summary>
    private static string Drawable(string text) =>
        new([.. text.Where(character => character == '\n' || (!char.IsControl(character) && char.GetUnicodeCategory(character) is not System.Globalization.UnicodeCategory.Format))]);

    [GeneratedRegex(@"(?<scheme>\b[A-Za-z][A-Za-z0-9+.\-]*://)[^\s/'""]*@", RegexOptions.CultureInvariant)]
    private static partial Regex UserInfo();

    [GeneratedRegex(@"(?<=[?&#;])(?<name>[^=&#;\s'""]*(?:token|key|sig|secret|password)[^=&#;\s'""]*)=[^&#;\s'""]*", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SecretParameter();
}
