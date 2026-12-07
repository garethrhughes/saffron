using Microsoft.Extensions.Logging;
using Microsoft.Maui.Dispatching;
using Saffron.Contracts.Workspace;

namespace Saffron.Platform.Linux.Files;

/// <summary>
/// The folder chooser on Linux (feature 0004, section 2.2, D-3). MAUI has no folder picker and the GTK4 backend's
/// Essentials package, which the head does not reference, has none either: this calls <c>Gtk.FileDialog</c>'s
/// <c>select_folder</c> (GTK 4.10) through GirCore, on the GLib main context, with the main window as parent.
/// <para>
/// Z-6: GirCore 0.8.1 offers only <c>SelectFolderAsync(parent)</c>, with no <c>Gio.Cancellable</c>. Nothing cancels
/// the dialog from code; it ends with the window. The token is honoured only before the dialog opens. Cancel, an error,
/// a path that is not absolute, and a document-portal path (<c>/run/user/&lt;uid&gt;/doc/</c>, which is not the real
/// folder: Saffron is not sandboxed, so the portal should not hand one back, V2c-11) all answer null.
/// </para>
/// The real dialog needs a person: the owner checks it by hand (<c>owner-run-2c.sh --dialog</c>).
/// </summary>
public sealed partial class Gtk4FolderPicker(ILogger<Gtk4FolderPicker> logger) : IFolderPicker, IFileChooser
{
    private const string PortalRoot = "/run/user/";
    private const string PortalDocuments = "/doc/";

    private Gtk.Window? _window;
    private IDispatcher? _dispatcher;

    /// <summary>The dialog's parent and the window's dispatcher. Call once, on the UI thread, when the window exists.</summary>
    public void Attach(Gtk.Window window, IDispatcher dispatcher)
    {
        _window = window;
        _dispatcher = dispatcher;
    }

    public Task<string?> PickFolderAsync(CancellationToken cancellationToken) => PickAsync(dialog => dialog.SelectFolderAsync(_window!), cancellationToken);

    /// <summary>A skill's package to import (feature 0012): <c>Gtk.FileDialog</c>'s <c>open</c>, by the same rules as a folder.</summary>
    public Task<string?> PickFileAsync(CancellationToken cancellationToken) => PickAsync(dialog => dialog.OpenAsync(_window!), cancellationToken);

    /// <summary>Where Export writes (feature 0012): <c>Gtk.FileDialog</c>'s <c>save</c>, starting from <paramref name="suggestedName"/>.</summary>
    public Task<string?> PickSaveFileAsync(string suggestedName, CancellationToken cancellationToken) => PickAsync(
        dialog =>
        {
            dialog.SetInitialName(suggestedName);
            return dialog.SaveAsync(_window!);
        },
        cancellationToken);

    private async Task<string?> PickAsync(Func<Gtk.FileDialog, Task<Gio.File?>> show, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_window is null || _dispatcher is not { } dispatcher)
        {
            NoWindow(logger);
            return null;
        }

        string? path = dispatcher.IsDispatchRequired
            ? await dispatcher.DispatchAsync(() => ShowAsync(show)).ConfigureAwait(false)
            : await ShowAsync(show).ConfigureAwait(false);
        string? accepted = Accept(path);
        Picked(logger, path is null ? "cancelled" : accepted is null ? "refused" : "chosen");
        return accepted;
    }

    /// <summary>The path the dialog gave, if Saffron may use it: absolute, and not a document-portal copy.</summary>
    public static string? Accept(string? path)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path))
        {
            return null;
        }

        bool portal = path.StartsWith(PortalRoot, StringComparison.Ordinal)
            && path.IndexOf(PortalDocuments, PortalRoot.Length, StringComparison.Ordinal) > PortalRoot.Length;
        return portal ? null : path;
    }

    private async Task<string?> ShowAsync(Func<Gtk.FileDialog, Task<Gio.File?>> show)
    {
        Gtk.FileDialog dialog = Gtk.FileDialog.New();
        dialog.SetModal(true);
        try
        {
            Gio.File? chosen = await show(dialog).ConfigureAwait(true);
            return chosen?.GetPath();
        }
        catch (GLib.GException)
        {
            // Dismissing the dialog is an error (GTK_DIALOG_ERROR_DISMISSED); its message may name a path, so none of it is logged.
            DialogEnded(logger);
            return null;
        }
    }

    [LoggerMessage(EventId = 2300, Level = LogLevel.Warning, Message = "The folder chooser was asked for before the window existed")]
    private static partial void NoWindow(ILogger logger);

    [LoggerMessage(EventId = 2301, Level = LogLevel.Information, Message = "The folder chooser closed: {Outcome}")]
    private static partial void Picked(ILogger logger, string outcome);

    [LoggerMessage(EventId = 2302, Level = LogLevel.Debug, Message = "The folder chooser ended without a folder")]
    private static partial void DialogEnded(ILogger logger);
}
