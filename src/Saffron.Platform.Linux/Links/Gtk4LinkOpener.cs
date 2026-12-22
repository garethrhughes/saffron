using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Dispatching;
using Saffron.Core.PullRequests;

namespace Saffron.Platform.Linux.Links;

/// <summary>
/// Opens a pull request's page in the user's browser on Linux (feature 0036, AC-14; ADR 0076, point 9): GTK's <c>Gtk.UriLauncher</c>
/// (GTK 4.10) through GirCore, on the GLib main context, with the main window as parent. The engine built the address and checked
/// it; this checks it again and hands on only <c>https://github.com/…</c> with no user, password or port. Saffron starts no
/// process of its own, and the address is never logged.
/// </summary>
public sealed partial class Gtk4LinkOpener(ILogger<Gtk4LinkOpener> logger) : ILinkOpener
{
    private const string GitHubHost = "github.com";

    private Gtk.Window? _window;
    private IDispatcher? _dispatcher;

    /// <summary>The launcher's parent and the window's dispatcher. Call once, on the UI thread, when the window exists.</summary>
    public void Attach(Gtk.Window window, IDispatcher dispatcher)
    {
        _window = window;
        _dispatcher = dispatcher;
    }

    public async Task<bool> OpenAsync(Uri link, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(link);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Accepts(link))
        {
            Refused(logger);
            return false;
        }

        if (_window is null || _dispatcher is not { } dispatcher)
        {
            NoWindow(logger);
            return false;
        }

        string address = link.AbsoluteUri;
        bool opened = dispatcher.IsDispatchRequired
            ? await dispatcher.DispatchAsync(() => LaunchAsync(address)).ConfigureAwait(false)
            : await LaunchAsync(address).ConfigureAwait(false);
        Launched(logger, opened ? "opened" : "failed");
        return opened;
    }

    /// <summary>
    /// The address may be handed on: absolute https on github.com itself, no user information or port, and a pull request's own page,
    /// <c>/owner/repo/pull/N</c>, with no query or fragment (review of stream C).
    /// </summary>
    public static bool Accepts(Uri link) =>
        link is { IsAbsoluteUri: true }
        && link.Scheme == Uri.UriSchemeHttps
        && string.Equals(link.Host, GitHubHost, StringComparison.OrdinalIgnoreCase)
        && link.IsDefaultPort
        && link.UserInfo.Length == 0
        && link.OriginalString.IndexOfAny(['?', '#']) < 0
        && PullRequestPage().IsMatch(link.AbsolutePath);

    [GeneratedRegex("^/[^/]+/[^/]+/pull/[0-9]+$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PullRequestPage();

    private async Task<bool> LaunchAsync(string address)
    {
        Gtk.UriLauncher launcher = Gtk.UriLauncher.New(address);
        try
        {
            return await launcher.LaunchAsync(_window).ConfigureAwait(true);
        }
        catch (GLib.GException)
        {
            // The message may name the address, so none of it is logged.
            return false;
        }
    }

    [LoggerMessage(EventId = 2310, Level = LogLevel.Warning, Message = "A link was asked to open before the window existed")]
    private static partial void NoWindow(ILogger logger);

    [LoggerMessage(EventId = 2311, Level = LogLevel.Warning, Message = "A link that is not a GitHub page was refused")]
    private static partial void Refused(ILogger logger);

    [LoggerMessage(EventId = 2312, Level = LogLevel.Information, Message = "A link was handed to the browser: {Outcome}")]
    private static partial void Launched(ILogger logger, string outcome);
}
