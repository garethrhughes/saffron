using Microsoft.Extensions.Logging;
using Microsoft.Maui.Dispatching;
using Saffron.Contracts.Windowing;
using Saffron.Core.Text;

namespace Saffron.Platform.Linux.Links;

/// <summary>
/// Opens a link of an agent's reply in the user's browser on Linux (feature 0041, AC-13; R-096): GTK's <c>Gtk.UriLauncher</c> (GTK 4.10) through GirCore, on
/// the GLib main context, with the main window as parent. The address is read again by the rule that made it, and handed on only when it is its own canonical
/// form: the very string, never one .NET wrote again. It is never logged, nor is what GTK says when it fails, which can name it.
/// </summary>
public sealed partial class Gtk4ReplyLinkOpener : IReplyLinkOpener
{
    private readonly ILogger _logger;
    private readonly Func<string, Task<bool>> _launch;
    private Gtk.Window? _window;
    private IDispatcher? _dispatcher;

    public Gtk4ReplyLinkOpener(ILogger<Gtk4ReplyLinkOpener> logger)
        : this(logger, null)
    {
    }

    /// <param name="launch">What stands in for GTK's launcher in a test.</param>
    internal Gtk4ReplyLinkOpener(ILogger logger, Func<string, Task<bool>>? launch)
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

    public async Task<bool> OpenAsync(string address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        cancellationToken.ThrowIfCancellationRequested();
        if (LinkAddress.Read(address)?.Address != address)
        {
            Refused(_logger);
            return false;
        }

        bool opened = await _launch(address).ConfigureAwait(false);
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

    [LoggerMessage(EventId = 2315, Level = LogLevel.Warning, Message = "A link of a reply was refused: it is not in the form that may be opened")]
    private static partial void Refused(ILogger logger);

    [LoggerMessage(EventId = 2316, Level = LogLevel.Information, Message = "A link of a reply was handed to the browser: {Outcome}")]
    private static partial void Launched(ILogger logger, string outcome);
}
