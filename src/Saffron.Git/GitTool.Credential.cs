using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// Asking the user's credential helper for a token (feature 0036, AC-2; ADR 0076, point 3), and reading the branch tip's message (AC-5).
/// The fill is <c>git credential fill</c> and nothing else: Saffron never approves, rejects, stores or erases a credential. The request is
/// checked before it is written; the reply is read straight into a <see cref="SecretText"/>, only <c>password</c> taken, and only when the
/// reply is for the host asked about over https. The bytes git printed are cleared once read. The log has the outcome code, whether it
/// was quiet, and milliseconds: never the host's path, the token, the helper, or how much git printed.
/// </summary>
public sealed partial class GitTool
{
    private const string HttpsProtocol = "https";
    private const string TerminalPromptsDisabled = "terminal prompts disabled";

    /// <summary>What git prints for a credential: protocol, host, path, user name, password, expiry, refresh token. Far below this.</summary>
    private const int MostCredentialBytes = 64 * 1024;

    /// <summary>A commit message is drafted into a title of 256 characters and a body of 64 KiB; anything larger is not read at all.</summary>
    private const int MostMessageBytes = 256 * 1024;

    public async Task<CredentialFill> FillCredentialAsync(CommitPlace place, CredentialRequest request, bool quiet, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(request);
        Stopwatch watch = Stopwatch.StartNew();
        CredentialFill fill;
        try
        {
            fill = await FillCoreAsync(place, request, quiet, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The runner killed git's whole process group, the helper with it, before it let go.
            fill = new CredentialNotFound(CredentialCodes.Cancelled);
        }

        CredentialLog(_logger, fill is CredentialNotFound notFound ? notFound.Code : CredentialCodes.Found, quiet, watch.ElapsedMilliseconds);
        return fill;
    }

    private async Task<CredentialFill> FillCoreAsync(CommitPlace place, CredentialRequest request, bool quiet, CancellationToken cancellationToken)
    {
        if (!IsUsable(place) || !IsCredentialHost(request.Host) || !IsCredentialPath(request.Path))
        {
            return NotFound(CredentialCodes.InvalidRequest);
        }

        (string? git, _) = _runtime.Current();
        if (git is null)
        {
            return NotFound(CredentialCodes.GitUnavailable);
        }

        // As before the push (ADR 0075's amendment, point 8): a helper, include or configuration file in the work tree refuses the fill.
        (string? refused, _, _) = await ScanUserConfigurationAsync(git, place, cancellationToken).ConfigureAwait(false);
        if (refused is not null)
        {
            return NotFound(refused == PushUnavailableCodes.TimedOut ? CredentialCodes.TimedOut : CredentialCodes.RepositoryUnsupported);
        }

        byte[] input = Encoding.UTF8.GetBytes($"protocol={HttpsProtocol}\nhost={request.Host}\npath={request.Path}\n\n");
        GitRun run = await _runner.RunAsync(
            git, "credential_fill", GitCommands.CredentialFill(place.GitDirectory, place.WorkTree), readOnly: true, [], quiet ? _options.QuietCredentialTimeout : _options.CredentialTimeout,
            cancellationToken, new GitCall(Input: input, MostOutputBytes: MostCredentialBytes, Credential: true, Quiet: quiet)).ConfigureAwait(false);
        try
        {
            return FillResult(run, request.Host);
        }
        finally
        {
            Array.Clear(run.Output);
        }
    }

    /// <summary>
    /// What git's run of the fill came to. A program that could not start is <see cref="CredentialCodes.GitUnavailable"/>; a run past the limit
    /// <see cref="CredentialCodes.TimedOut"/>. A failure because git would have had to ask in a terminal is <see cref="CredentialCodes.None"/>:
    /// no helper had one. Any other failure, and a reply that is not for <paramref name="host"/> over https or has no password, is
    /// <see cref="CredentialCodes.HelperFailed"/>.
    /// </summary>
    private static CredentialFill FillResult(GitRun run, string host)
    {
        if (run.NotStarted)
        {
            return NotFound(CredentialCodes.GitUnavailable);
        }

        if (run.TimedOut)
        {
            return NotFound(CredentialCodes.TimedOut);
        }

        if (!run.Succeeded)
        {
            return NotFound(run.ExitCode != 0 && run.ErrorText.Contains(TerminalPromptsDisabled, StringComparison.Ordinal) ? CredentialCodes.None : CredentialCodes.HelperFailed);
        }

        string? protocol = null;
        string? replyHost = null;
        string? password = null;
        foreach (string line in Encoding.UTF8.GetString(run.Output).Split('\n'))
        {
            int equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                continue;
            }

            string key = line[..equals];
            string value = line[(equals + 1)..];
            switch (key)
            {
                case "protocol" when protocol is null:
                    protocol = value;
                    break;
                case "host" when replyHost is null:
                    replyHost = value;
                    break;
                case "password" when password is null:
                    password = value;
                    break;
                case "protocol" or "host" or "password":
                    // Said twice: not a reply Saffron reads.
                    return NotFound(CredentialCodes.HelperFailed);
                default:
                    // username, password_expiry_utc, oauth_refresh_token and anything else are dropped unread.
                    break;
            }
        }

        bool forTheHost = string.Equals(replyHost, host, StringComparison.Ordinal) && (protocol is null || string.Equals(protocol, HttpsProtocol, StringComparison.Ordinal));
        return forTheHost && !string.IsNullOrEmpty(password) ? new CredentialFound(new SecretText(password)) : NotFound(CredentialCodes.HelperFailed);
    }

    public async Task<string?> ReadTipMessageAsync(CommitPlace place, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        (string? git, _) = _runtime.Current();
        if (git is null || !IsUsable(place))
        {
            TipMessageLog(_logger, git is null ? PushUnavailableCodes.GitUnavailable : FailedCode);
            return null;
        }

        string reference = place.Branch is string branch && GitCommands.IsPushName(branch) ? HeadsPrefix + branch : "HEAD";
        GitRun read = await _runner.RunAsync(
            git, "tip_message", GitCommands.TipMessage(place.GitDirectory, reference), readOnly: true, [], _options.CommandTimeout, cancellationToken,
            new GitCall(MostOutputBytes: MostMessageBytes)).ConfigureAwait(false);
        if (!read.Succeeded)
        {
            TipMessageLog(_logger, read.TimedOut ? TimedOutCode : FailedCode);
            return null;
        }

        return read.Text.TrimEnd('\n', '\r');
    }

    private static CredentialNotFound NotFound(string code) => new(code);

    private static bool IsCredentialHost(string? host) => host is { Length: > 0 and <= 253 } && CredentialHost().IsMatch(host);

    private static bool IsCredentialPath(string? path) =>
        path is { Length: > 0 and <= 512 } && CredentialPath().IsMatch(path) && path.Split('/').All(part => part is not ("." or ".."));

    [GeneratedRegex(@"^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]*[a-z0-9])?)*$", RegexOptions.CultureInvariant)]
    private static partial Regex CredentialHost();

    [GeneratedRegex(@"^[A-Za-z0-9._-]+(?:/[A-Za-z0-9._-]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex CredentialPath();

    // The outcome code, whether quiet, and milliseconds. Never the host's path, the token, the helper, or the reply's size.
    [LoggerMessage(EventId = 6020, Level = LogLevel.Information, Message = "Git credential fill: {Outcome}, quiet {Quiet}, {ElapsedMilliseconds} ms")]
    private static partial void CredentialLog(ILogger logger, string outcome, bool quiet, long elapsedMilliseconds);

    [LoggerMessage(EventId = 6021, Level = LogLevel.Debug, Message = "Git tip message not read: {Code}")]
    private static partial void TipMessageLog(ILogger logger, string code);
}
