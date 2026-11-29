using System.Text.Json;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Spike.UI;

namespace Spike.Linux;

/// <summary>
/// Writes one box per element carrying a design id: the box GTK actually allocated and drew (widget bounds in
/// window coordinates) and the box MAUI's layout computed (Frame offsets summed up the tree).
/// </summary>
public static class GeometryDump
{
    public static void Write(Page page, string path)
    {
        var rootWidget = (Gtk.Widget)page.Handler!.PlatformView!;
        var window = (Gtk.Widget?)rootWidget.GetRoot() ?? rootWidget;
        var list = new List<Dictionary<string, object?>>();

        foreach (var element in ((IVisualTreeElement)page).GetVisualTreeDescendants())
        {
            if (element is not VisualElement ve || Design.GetId(ve) is not { } id)
                continue;

            var entry = new Dictionary<string, object?> { ["id"] = id, ["type"] = ve.GetType().Name };
            double mx = 0, my = 0;
            for (Element? e = ve; e is VisualElement v && e is not Page; e = e.Parent)
            {
                mx += v.X;
                my += v.Y;
            }
            entry["maui"] = new { x = R(mx), y = R(my), w = R(ve.Width), h = R(ve.Height) };

            if (ve.Handler?.PlatformView is Gtk.Widget widget && widget.ComputeBounds(window, out var bounds))
            {
                entry["gtk"] = new { x = R(bounds.GetX()), y = R(bounds.GetY()), w = R(bounds.GetWidth()), h = R(bounds.GetHeight()) };
                if (widget is Gtk.Label label)
                    entry["label"] = NativeProbe.Describe(label);
            }
            list.Add(entry);
        }

        File.WriteAllText(path, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
    }

    static double R(double v) => Math.Round(v, 3);
}

public static class NativeProbe
{
    public static Dictionary<string, object?> Describe(Gtk.Label label)
    {
        var info = new Dictionary<string, object?>();
        var layout = label.GetLayout();
        layout.GetSize(out int w, out int h);
        info["text"] = label.GetText();
        info["markup"] = label.GetLabel();
        info["layoutWidthPx"] = Math.Round(w / 1024.0, 3);
        info["layoutHeightPx"] = Math.Round(h / 1024.0, 3);
        info["lineCount"] = layout.GetLineCount();
        info["ellipsizeMode"] = label.GetEllipsize().ToString();
        info["isEllipsized"] = layout.IsEllipsized();
        info["wrap"] = label.GetWrap();
        info["selectable"] = label.GetSelectable();
        var context = label.GetPangoContext();
        var description = context.GetFontDescription();
        if (description != null)
        {
            info["requestedFont"] = description.ToString();
            var font = context.LoadFont(description);
            info["loadedFont"] = font?.Describe()?.ToString();
        }
        return info;
    }
}
