using Microsoft.Maui;
using Microsoft.Maui.Handlers;
using Saffron.Contracts.Windowing;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// A list's rows and a long table's cells are views used again, and on this backend a view stays where it was first added among the others of its layout: a
/// screen reader, which takes them in that order, read a table's rows as they had come into view (review of feature 0041, m-2). A view that has got another
/// place asks for it with <see cref="SiblingOrder"/>, and its widget is moved there; how it is laid out, and its focus, stay. Not needed once MAUI can
/// move a layout's child.
/// </summary>
public static class ReusedViewsAreReadOutOfOrder
{
    public static void Register() => ViewHandler.ViewCommandMapper.AppendToMapping(SiblingOrder.Command, (handler, _, args) =>
    {
        if (args is SiblingOrder order && handler.PlatformView is Gtk.Widget widget && widget.GetParent() is { } parent)
        {
            widget.InsertBefore(parent, (order.Next as IView)?.Handler?.PlatformView as Gtk.Widget);
        }
    });
}
