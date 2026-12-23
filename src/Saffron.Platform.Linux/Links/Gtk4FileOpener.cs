using Microsoft.Extensions.Logging;
using Microsoft.Maui.Dispatching;
using Saffron.Contracts.Windowing;
using Saffron.Core.Diagnostics;

namespace Saffron.Platform.Linux.Links;

/// <summary>
/// Opens a settings file in the program the desktop opens it with on Linux (feature 0040, AC-10): GTK's <c>Gtk.FileLauncher</c> (GTK 4.10)
/// through GirCore, on the GLib main context, with the main window as parent. It is given the file and no command line, so there is no shell and
/// nothing to quote. Only a plain <c>.yml</c> file at a full path is handed on, and never a link; the path is never logged.
/// </summary>
public sealed partial class Gtk4FileOpener : IFileOpener
{
    private const string SettingsFile = ".yml";

    private readonly IFileIdentityReader _files;
    private readonly ILogger _logger;
    private readonly Func<string, Task<bool>> _launch;
    private Gtk.Window? _window;
    private IDispatcher? _dispatcher;

    public Gtk4FileOpener(IFileIdentityReader files, ILogger<Gtk4FileOpener> logger)
        : this(files, logger, null)
    {
    }

    /// <param name="launch">What stands in for GTK's launcher in a test.</param>
    internal Gtk4FileOpener(IFileIdentityReader files, ILogger logger, Func<string, Task<bool>>? launch)
    {
        _files = files;
        _logger = logger;
        _launch = launch ?? OnUiThreadAsync;
    }

    /// <summary>The launcher's parent and the window's dispatcher. Call once, on the UI thread, when the window exists.</summary>
    public void Attach(Gtk.Window window, IDispatcher dispatcher)
    {
        _window = window;
        _dispatcher = dispatcher;
    }

    public async Task<bool> OpenAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(path) || !path.EndsWith(SettingsFile, StringComparison.Ordinal) || _files.Read(path) is not { IsRegularFile: true })
        {
            Refused(_logger);
            return false;
        }

        bool opened = await _launch(path).ConfigureAwait(false);
        Launched(_logger, opened ? "opened" : "failed");
        return opened;
    }

    private async Task<bool> OnUiThreadAsync(string path)
    {
        if (_window is null || _dispatcher is not { } dispatcher)
        {
            return false;
        }

        return dispatcher.IsDispatchRequired
            ? await dispatcher.DispatchAsync(() => LaunchAsync(path)).ConfigureAwait(false)
            : await LaunchAsync(path).ConfigureAwait(false);
    }

    private async Task<bool> LaunchAsync(string path)
    {
        Gtk.FileLauncher launcher = Gtk.FileLauncher.New(Gio.FileHelper.NewForPath(path));
        try
        {
            return await launcher.LaunchAsync(_window).ConfigureAwait(true);
        }
        catch (GLib.GException)
        {
            // The message may name the path, so none of it is logged.
            return false;
        }
    }

    [LoggerMessage(EventId = 2313, Level = LogLevel.Warning, Message = "A file that is not a plain settings file was not opened")]
    private static partial void Refused(ILogger logger);

    [LoggerMessage(EventId = 2314, Level = LogLevel.Information, Message = "A settings file was handed to the desktop: {Outcome}")]
    private static partial void Launched(ILogger logger, string outcome);
}
