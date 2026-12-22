using Saffron.Contracts.Threads;

namespace Saffron.Platform.Linux.Notifications;

/// <summary>
/// The action a click on a thread's notification activates (feature 0037, AC-15; ADR 0077 point 14), beside
/// <see cref="Windowing.Gtk4SingleInstance.PresentAction"/>. Every action of the application is on the session bus, so any
/// program there can activate this one with any text: it brings the window forward, as <c>present</c> does, and passes on only
/// what has the exact shape of a thread's id. The app then selects that thread if it has it, and does nothing else.
/// </summary>
public static class OpenThreadAction
{
    public const string Name = "open-thread";

    /// <summary>A thread's id is a GUID written as 32 lower-case hexadecimal digits.</summary>
    private const int IdLength = 32;

    /// <summary>Makes this process's application answer the action.</summary>
    /// <param name="present">Brings the window forward; called on the UI thread.</param>
    /// <param name="open">Given a well-formed id, which may name no thread; called on the UI thread, after <paramref name="present"/>.</param>
    public static void Serve(Action present, Action<ThreadId> open)
    {
        if (Gio.Application.GetDefault() is not { } application || application.LookupAction(Name) is not null)
        {
            return;
        }

        application.AddAction(Create(present, open));
    }

    public static Gio.SimpleAction Create(Action present, Action<ThreadId> open)
    {
        ArgumentNullException.ThrowIfNull(present);
        ArgumentNullException.ThrowIfNull(open);
        Gio.SimpleAction action = Gio.SimpleAction.New(Name, GLib.VariantType.String);
        action.OnActivate += (_, activated) =>
        {
            present();
            if (ThreadOf(activated.Parameter) is ThreadId thread)
            {
                open(thread);
            }
        };
        return action;
    }

    /// <summary>The thread a target names, or null for anything that is not the shape of an id. Its size is checked before its text is read.</summary>
    private static ThreadId? ThreadOf(GLib.Variant? target)
    {
        // A string variant's size is its UTF-8 bytes and the zero that ends them.
        if (target is null || target.GetSize() != IdLength + 1)
        {
            return null;
        }

        string id = target.GetString(out _);
        return id.Length == IdLength && id.All(char.IsAsciiHexDigitLower) ? new ThreadId(id) : null;
    }
}
