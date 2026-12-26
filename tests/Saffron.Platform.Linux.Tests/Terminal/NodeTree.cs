using System.Runtime.InteropServices;

namespace Saffron.Platform.Linux.Tests.Terminal;

/// <summary>What is in a GTK render node, for the tests of what is drawn. Kept until disposed of.</summary>
internal sealed partial class NodeTree : IDisposable
{
    private const string Gtk4 = "libgtk-4.so.1";
    private const string Pango = "libpango-1.0.so.0";
    private const int PangoScale = 1024;

    private readonly nint _root;
    private readonly List<int> _filled = [];
    private int _clips;

    public NodeTree(nint snapshot)
    {
        _root = gtk_snapshot_free_to_node(snapshot);
        Walk(_root, 0);
    }

    /// <summary>A text's colour and its font's size, in the order they are drawn.</summary>
    public List<(int Rgb, double Size)> Texts { get; } = [];

    /// <summary>The nodes that are rows: each is a clip with none in it.</summary>
    public List<nint> Rows { get; } = [];

    /// <summary>The colours that are in no clip.</summary>
    public List<int> Outside { get; } = [];

    /// <summary>How many boxes, filled or as a ring, are of that colour.</summary>
    public int Colours(int rgb) => _filled.Count(filled => filled == rgb);

    /// <summary>GTK without a display makes nodes from 4.22 on (seen here); before, only once it was started with one.</summary>
    public static bool CanMakeNodes { get; } = GtkLibrary.HasDisplay || Gtk.Functions.GetMinorVersion() >= 22;

    /// <summary>GskRenderNode: a GTypeInstance, then its count.</summary>
    public static int References(nint node) => Marshal.ReadInt32(node, nint.Size);

    public static nint Keep(nint node) => gsk_render_node_ref(node);

    public static void LetGo(nint node) => gsk_render_node_unref(node);

    public static nint NewSnapshot() => gtk_snapshot_new();

    private void Walk(nint node, int clips)
    {
        switch (node == 0 ? Gsk.RenderNodeType.NotARenderNode : (Gsk.RenderNodeType)gsk_render_node_get_node_type(node))
        {
            case Gsk.RenderNodeType.ContainerNode:
                for (uint at = 0; at < gsk_container_node_get_n_children(node); at++)
                {
                    Walk(gsk_container_node_get_child(node, at), clips);
                }

                break;
            case Gsk.RenderNodeType.TransformNode:
                Walk(gsk_transform_node_get_child(node), clips);
                break;
            case Gsk.RenderNodeType.ClipNode:
                int inner = _clips++;
                Walk(gsk_clip_node_get_child(node), clips + 1);
                if (_clips == inner + 1)
                {
                    Rows.Add(node);
                }

                break;
            case Gsk.RenderNodeType.RoundedClipNode:
                Walk(gsk_rounded_clip_node_get_child(node), clips + 1);
                break;
            case Gsk.RenderNodeType.ColorNode:
                int colour = Rgb(gsk_color_node_get_color(node));
                _filled.Add(colour);
                if (clips == 0)
                {
                    Outside.Add(colour);
                }

                break;
            case Gsk.RenderNodeType.BorderNode:
                // The first of its four sides.
                _filled.Add(Rgb(gsk_border_node_get_colors(node)));
                break;
            case Gsk.RenderNodeType.TextNode:
                nint font = pango_font_describe_with_absolute_size(gsk_text_node_get_font(node));
                Texts.Add((Rgb(gsk_text_node_get_color(node)), (double)pango_font_description_get_size(font) / PangoScale));
                pango_font_description_free(font);
                break;
            default:
                break;
        }
    }

    // A GdkRGBA.
    private static int Rgb(nint colour)
    {
        float[] channels = new float[3];
        Marshal.Copy(colour, channels, 0, 3);
        return channels.Aggregate(0, (rgb, channel) => (rgb << 8) | (int)Math.Round(channel * 255));
    }

    public void Dispose()
    {
        if (_root != 0)
        {
            gsk_render_node_unref(_root);
        }
    }

    [LibraryImport(Gtk4)]
    private static partial nint gtk_snapshot_new();

    [LibraryImport(Gtk4)]
    private static partial nint gtk_snapshot_free_to_node(nint snapshot);

    [LibraryImport(Gtk4)]
    private static partial nint gsk_render_node_ref(nint node);

    [LibraryImport(Gtk4)]
    private static partial void gsk_render_node_unref(nint node);

    [LibraryImport(Gtk4)]
    private static partial int gsk_render_node_get_node_type(nint node);

    [LibraryImport(Gtk4)]
    private static partial uint gsk_container_node_get_n_children(nint node);

    [LibraryImport(Gtk4)]
    private static partial nint gsk_container_node_get_child(nint node, uint at);

    [LibraryImport(Gtk4)]
    private static partial nint gsk_transform_node_get_child(nint node);

    [LibraryImport(Gtk4)]
    private static partial nint gsk_clip_node_get_child(nint node);

    [LibraryImport(Gtk4)]
    private static partial nint gsk_rounded_clip_node_get_child(nint node);

    [LibraryImport(Gtk4)]
    private static partial nint gsk_color_node_get_color(nint node);

    [LibraryImport(Gtk4)]
    private static partial nint gsk_border_node_get_colors(nint node);

    [LibraryImport(Gtk4)]
    private static partial nint gsk_text_node_get_color(nint node);

    [LibraryImport(Gtk4)]
    private static partial nint gsk_text_node_get_font(nint node);

    [LibraryImport(Pango)]
    private static partial nint pango_font_describe_with_absolute_size(nint font);

    [LibraryImport(Pango)]
    private static partial int pango_font_description_get_size(nint font);

    [LibraryImport(Pango)]
    private static partial void pango_font_description_free(nint font);
}
