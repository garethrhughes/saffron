using Microsoft.Extensions.Logging;
using Microsoft.Maui.Dispatching;
using Saffron.Contracts.Common;
using Saffron.Core.Connections;
using Saffron.Core.Text;

namespace Saffron.Platform.Linux.Links;

/// <summary>
/// Opens the page of a sign-in in the user's browser on Linux (feature 0043, AC-10; R-097): the way a link of a reply is opened, apart from it, so that
/// neither can be reached through the other. The address is https, at most <see cref="SignInRules.MostPageCharacters"/> long and its own canonical form, or
/// it isn't opened. It holds what guards the answer: it is never logged, nor is what GTK says when it fails, which can name it.
/// </summary>
public sealed partial class Gtk4SignInPageOpener : ISignInPageOpener
{
    private const string Https = "https://";

    private readonly ILogger _logger;
    private readonly Func<string, Task<bool>> _launch;
    private Gtk.Window? _window;
    private IDispatcher? _dispatcher;

    public Gtk4SignInPageOpener(ILogger<Gtk4SignInPageOpener> logger)
        : this(logger, null)
    {
    }

    /// <param name="launch">What stands in for GTK's launcher in a test.</param>
    internal Gtk4SignInPageOpener(ILogger logger, Func<string, Task<bool>>? launch)
    {
        _logger = logger;
        _launch = launch ?? OnUiThreadAsync;
    }

    /// <summary>The launcher's parent and the window's dispatcher. Call once, on the UI thread, when the window exists.</summary>
    public void Attach(Gtk.Window window, IDispatcher dispatcher)
    {
        _window = window;
        _dispatcher = dispatcher;
    }

    public async Task<bool> OpenAsync(SecretText address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        cancellationToken.ThrowIfCancellationRequested();
        string page = address.Reveal();
        if (!page.StartsWith(Https, StringComparison.Ordinal) || LinkAddress.Read(page, title: null, SignInRules.MostPageCharacters)?.Address != page)
        {
            Refused(_logger);
            return false;
        }

        bool opened = await _launch(page).ConfigureAwait(false);
        Launched(_logger, opened ? "opened" : "failed");
        return opened;
    }

    private async Task<bool> OnUiThreadAsync(string address)
    {
        if (_window is null || _dispatcher is not { } dispatcher)
        {
            return false;
        }

        return dispatcher.IsDispatchRequired
            ? await dispatcher.DispatchAsync(() => LaunchAsync(address)).ConfigureAwait(false)
            : await LaunchAsync(address).ConfigureAwait(false);
    }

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

    [LoggerMessage(EventId = 2317, Level = LogLevel.Warning, Message = "The page of a sign-in was refused: its address is not in the form that may be opened")]
    private static partial void Refused(ILogger logger);

    [LoggerMessage(EventId = 2318, Level = LogLevel.Information, Message = "The page of a sign-in was handed to the browser: {Outcome}")]
    private static partial void Launched(ILogger logger, string outcome);
}
