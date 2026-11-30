using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Spike.UI;

namespace Spike.Linux;

/// <summary>Native Gtk.Button whose child is the MAUI content's native widget.</summary>
public sealed class ContentButtonHandler : GtkViewHandler<ContentButton, Gtk.Button>
{
    public static readonly PropertyMapper<ContentButton, ContentButtonHandler> ButtonMapper = new(ViewMapper)
    {
        [nameof(ContentView.Content)] = MapContent,
        ["ChromeKind"] = (handler, view) => S6Chrome.ApplyKind(handler.PlatformView, view),
        // The backend maps SemanticProperties.Description to the accessible *description*; an icon-only button then
        // has no accessible name. Give it one.
        ["AccessibleName"] = (handler, view) =>
        {
            if (SemanticProperties.GetDescription(view) is { Length: > 0 } name && Env.Get("SPIKE_S6_A11Y_NAME", "1") == "1")
                gtk_accessible_update_property(handler.PlatformView.Handle.DangerousGetHandle(), (int)Gtk.AccessibleProperty.Label, name, -1);
        },
    };

    // GirCore 0.8.1 has no public wrapper for this; the backend reaches it by reflection. Spike only: a direct call.
    [System.Runtime.InteropServices.DllImport("libgtk-4.so.1")]
    static extern void gtk_accessible_update_property(IntPtr self, int property,
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string value, int terminator);

    public ContentButtonHandler() : base(ButtonMapper)
    {
    }

    protected override Gtk.Button CreatePlatformView() => Gtk.Button.New();

    protected override void ConnectHandler(Gtk.Button platformView)
    {
        base.ConnectHandler(platformView);
        platformView.OnClicked += OnClicked;
    }

    protected override void DisconnectHandler(Gtk.Button platformView)
    {
        platformView.OnClicked -= OnClicked;
        base.DisconnectHandler(platformView);
    }

    void OnClicked(Gtk.Button sender, EventArgs args) => VirtualView?.RaiseClicked();

    static void MapContent(ContentButtonHandler handler, ContentButton view)
    {
        if (view.Content is IView content && handler.MauiContext is { } context)
        {
            var child = (Gtk.Widget)content.ToPlatform(context);
            child.SetHalign(Gtk.Align.Center);   // GTK centres the face inside the padding and minimum size
            child.SetValign(Gtk.Align.Center);
            child.SetHexpand(false);
            child.SetVexpand(false);
            handler.PlatformView.SetChild(child);
        }
    }

    public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
    {
        // Size the child to the MAUI content, then let GTK add the CSS padding, border and minimum size.
        if (VirtualView?.Content is IView content && PlatformView.GetChild() is { } child)
        {
            var size = content.Measure(double.PositiveInfinity, double.PositiveInfinity);
            child.SetSizeRequest((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height));
        }
        return base.GetDesiredSize(widthConstraint, heightConstraint);
    }

    public override void PlatformArrange(Rect rect)
    {
        base.PlatformArrange(rect);
        if (VirtualView?.Content is IView content)
            content.Arrange(new Rect(0, 0, content.DesiredSize.Width, content.DesiredSize.Height));
    }
}

/// <summary>S6 correction layer: one application-wide stylesheet, CSS classes from <see cref="Chrome"/>, and the missing events.</summary>
public static class S6Chrome
{
    public static string Css { get; private set; } = "";

    public static void Configure(MauiAppBuilder builder)
    {
        builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<ContentButton, ContentButtonHandler>());

        ButtonHandler.Mapper.AppendToMapping("ChromeKind", (handler, button) => ApplyKind(handler.PlatformView, button));
        EditorHandler.Mapper.AppendToMapping("ChromeKind", (handler, editor) =>
        {
            ApplyKind(handler.PlatformView, editor);
            // The stock handler sets valign=start, which makes GTK give the view its natural height whatever MAUI arranges.
            handler.PlatformView.SetValign(Gtk.Align.Fill);
            // GtkTextView swallows Tab as a tab character by default, which traps keyboard focus in the composer.
            if (Env.Get("SPIKE_S6_ACCEPTS_TAB", "0") != "1")
                handler.PlatformView.SetAcceptsTab(false);
        });
        EditorHandler.Mapper.AppendToMapping(nameof(ITextAlignment.VerticalTextAlignment), (handler, _) => handler.PlatformView.SetValign(Gtk.Align.Fill));

        var wired = new HashSet<nint>();
        EntryHandler.Mapper.AppendToMapping("ChromeKind", (handler, entry) =>
        {
            ApplyKind(handler.PlatformView, entry);
            // The stock handler never connects GtkEntry::activate, so Entry.Completed never fires.
            if (wired.Add(handler.PlatformView.Handle.DangerousGetHandle()))
                handler.PlatformView.OnActivate += (_, _) => handler.VirtualView?.Completed();
        });
    }

    public static void ApplyKind(Gtk.Widget widget, object view)
    {
        if (view is not BindableObject bindable || Chrome.GetKind(bindable) is not { Length: > 0 } kind)
            return;
        widget.AddCssClass("sf");
        widget.AddCssClass(kind);
    }

    /// <summary>Loaded once, after GTK is up. Colours come from the palette roles; nothing is set per widget.</summary>
    public static void LoadStylesheet()
    {
        string C(string role)
        {
            var c = Palette.Get(role);
            return $"#{(int)Math.Round(c.Red * 255):x2}{(int)Math.Round(c.Green * 255):x2}{(int)Math.Round(c.Blue * 255):x2}";
        }

        string ink = C("title-ink"), border = C("border-color"), raised = C("surface-raised"), accent = C("accent"), primary = C("primary"),
               primaryFg = C("primary-fg"), surfaceAlt = C("surface-alt"), secondary = C("text-secondary");
        string ring = $"0 0 0 2px alpha({accent}, 0.35)";      // the plan's FocusRing role
        string selection = $"alpha({accent}, 0.28)";           // the plan's SelectionBg role

        Css = $$"""
            /* Button: every piece of theme chrome is named, because 'all: unset' would also drop the font MAUI sets. */
            button.sf {
              min-width: 0; min-height: 0; margin: 0; padding: 6px 12px;
              border: 1px solid {{border}}; border-radius: 8px;
              background-image: none; background-color: {{raised}}; color: {{ink}};
              box-shadow: none; text-shadow: none; outline: none; -gtk-icon-shadow: none;
              transition: none;
            }
            button.sf > label { line-height: 1.11538; padding: 0; margin: 0; }
            button.sf.raised:hover { background-color: mix({{raised}}, {{ink}}, 0.08); }
            button.sf.raised:active { background-color: mix({{raised}}, {{ink}}, 0.16); }
            button.sf.ghost { background-color: transparent; padding: 5px 10px; }
            button.sf.chip { background-color: transparent; padding: 4px 9px; }
            button.sf.ghost:hover, button.sf.chip:hover { background-color: alpha({{ink}}, 0.08); }
            button.sf.ghost:active, button.sf.chip:active { background-color: alpha({{ink}}, 0.16); }
            button.sf.primary { border: none; padding: 0; min-width: 30px; min-height: 30px; background-color: {{primary}}; color: {{primaryFg}}; }
            button.sf.primary:hover { background-color: mix({{primary}}, #ffffff, 0.10); }
            button.sf.primary:active { background-color: mix({{primary}}, #000000, 0.12); }
            button.sf:focus-visible { box-shadow: {{ring}}; outline: none; }
            button.sf:disabled { opacity: 0.5; }

            /* Entry */
            entry.sf {
              min-width: 0; min-height: 0; margin: 0; padding: 8px 10px;
              border: 1px solid {{border}}; border-radius: 8px;
              background-image: none; background-color: {{surfaceAlt}}; color: {{ink}}; caret-color: {{accent}};
              box-shadow: none; outline: none; transition: none;
            }
            entry.sf > text { min-height: 0; padding: 0; margin: 0; }
            entry.sf > image { min-height: 0; min-width: 0; padding: 0; margin: 0; }
            entry.sf > text > placeholder { color: {{secondary}}; opacity: 1; }
            entry.sf > text > selection { background-color: {{selection}}; color: {{ink}}; }
            entry.sf:focus-within { border-color: {{accent}}; box-shadow: {{ring}}; outline: none; }

            /* Editor (the composer's text area: no frame of its own) */
            textview.sf, textview.sf > text { background: none; background-color: transparent; color: {{ink}}; caret-color: {{accent}}; }
            textview.sf { padding: 1px 2px; line-height: 1.11538; outline: none; transition: none; }
            textview.sf > text > selection { background-color: {{selection}}; color: {{ink}}; }
            scrolledwindow.sf-composer > scrollbar { background: none; border: none; }
            """;
        var provider = Gtk.CssProvider.New();
        provider.OnParsingError += (_, args) => Harness.Log($"CSS PARSE ERROR {args.Error.Message}");
        provider.LoadFromString(Css);
        Gtk.StyleContext.AddProviderForDisplay(Gdk.Display.GetDefault()!, provider, Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION + 50);
    }
}
