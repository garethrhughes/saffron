using System.Diagnostics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Spike.UI;

/// <summary>
/// S6: stock Button, Entry and Editor wearing the design's chrome. The composer sits where the Main frame has it
/// (section x 304..1020, composer wrapper padding 8 24 16), so its boxes can be compared with the reference.
/// </summary>
public sealed class S6Page : ContentPage
{
    public const double EditorLine = 14 * 1.45;          // the frame's input: 14px, inherited line-height 1.45
    public const double EditorMinHeight = EditorLine + 2; // plus the input's 1px top and bottom padding
    public const double EditorMaxHeight = EditorLine * 6 + 2;

    public Dictionary<string, View> Controls { get; } = [];
    public Editor Composer { get; }
    public ScrollView ComposerScroll { get; }
    public Label ComposerPlaceholder { get; }
    public Entry Field { get; }
    public List<double> AutoSizeCostMs { get; } = [];
    public event Action<string>? Event;
    public static bool DeferredMeasure { get; set; } = true;

    /// <summary>true: the head sizes the composer from the native scroll extent; false: the MAUI-only measure below.</summary>
    public static bool NativeAutoSize { get; set; }

    public void SetComposerHeight(double contentHeight)
    {
        double height = Math.Clamp(contentHeight, EditorMinHeight, EditorMaxHeight);
        if (Math.Abs(ComposerScroll.HeightRequest - height) > 0.01)
            ComposerScroll.HeightRequest = height;
    }

    public S6Page()
    {
        BackgroundColor = Palette.Get("surface");

        // Buttons, top of the thread column.
        var raised = Add("btn:raised", Text("Pause", "raised", "Geist500", 13));
        var raisedDisabled = Add("btn:raised-disabled", Text("Commit", "raised", "Geist500", 13));
        raisedDisabled.IsEnabled = false;
        var ghostText = Add("btn:ghost-text", Text("Whole thread", "ghost", "Geist500", 13));
        var diff = Add("cbtn:ghost-diff", Face("ghost", Row(8, Lbl("Diff", "Geist500", 13, "title-ink"), Kbd("Ctrl D"))));
        var buttons = new HorizontalStackLayout { Spacing = 12, Children = { raised, raisedDisabled, ghostText, diff } };

        // Entry: the bordered field from the Providers and Connections frames (mono 12, padding 8 10, radius 8).
        Field = new Entry { Placeholder = "[YOUR AWS PROFILE]", FontFamily = "GeistMono400", FontSize = 12, WidthRequest = 355, HorizontalOptions = LayoutOptions.Start };
        Chrome.SetKind(Field, "field");
        Add("entry:field", Field);
        Field.Completed += (_, _) => Event?.Invoke($"completed entry:field text={Field.Text}");
        Field.TextChanged += (_, e) => Event?.Invoke($"text entry:field {e.NewTextValue}");

        var top = new VerticalStackLayout { Spacing = 24, Padding = new Thickness(24, 20), Children = { buttons, Field } };

        // Composer.
        Composer = new Editor { FontFamily = "Geist400", FontSize = 14, AutoSize = EditorAutoSizeOption.TextChanges };
        Chrome.SetKind(Composer, "composer");
        Add("editor:composer", Composer);
        ComposerScroll = new ScrollView { Content = Composer, Orientation = ScrollOrientation.Vertical, HeightRequest = EditorMinHeight, VerticalScrollBarVisibility = ScrollBarVisibility.Default };
        Design.SetId(ComposerScroll, "input:#dr-msg");
        ComposerPlaceholder = new Label
        {
            Text = "Steer the developer, or queue a message for the next step", FontFamily = "Geist400", FontSize = 14,
            TextColor = Palette.Get("text-secondary"), InputTransparent = true, Margin = new Thickness(2, 1, 0, 0),
            VerticalOptions = LayoutOptions.Start, LineBreakMode = LineBreakMode.TailTruncation,
        };
        Design.SetId(ComposerPlaceholder, "placeholder:composer");
        // Measured twice: at once (typing: no visible lag) and again from the dispatcher, because GtkTextView has not
        // laid out a multi-line paste yet when TextChanged fires and still reports its old height.
        Composer.TextChanged += (_, _) =>
        {
            OnComposerTextChanged();
            if (DeferredMeasure)
                Dispatcher.Dispatch(OnComposerTextChanged);
        };
        var editorCell = new Grid { Children = { ComposerScroll, ComposerPlaceholder } };

        var send = Add("button:Send", Face("primary", Icon("M12 19V5|m6 11 6-6 6 6", 14, 2.5, "primary-fg")));
        SemanticProperties.SetDescription(send, "Send");
        var chips = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
        chips.Add(Add("button:developer", Face("chip", Row(6, Lbl("developer", "Geist500", 12, "title-ink"), Chevron()))), 0);
        chips.Add(Add("button:sonnet", Face("chip", Row(6, Lbl("sonnet", "GeistMono400", 12, "title-ink"), Chevron()))), 1);
        chips.Add(Add("button:Ask before edits", Face("chip", Row(6, Lbl("Ask before edits", "Geist500", 12, "title-ink"), Chevron()))), 2);
        chips.Add(send, 4);
        foreach (var child in chips.Children.OfType<View>())
            child.VerticalOptions = LayoutOptions.Center;

        var composerBox = new Border
        {
            Stroke = Palette.Get("border-color"), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 12 },
            BackgroundColor = Palette.Get("surface-alt"), Padding = new Thickness(14, 12, 14, 10), Margin = new Thickness(24, 8, 24, 16),
            Content = new VerticalStackLayout { Spacing = 10, Children = { editorCell, chips } },
        };
        Design.SetId(composerBox, "composer");

        var thread = new Grid { RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        thread.Add(top, 0, 0);
        thread.Add(composerBox, 0, 1);
        var root = new Grid { ColumnDefinitions = [new(304), new(716), new(GridLength.Star)] };
        root.Add(thread, 1, 0);
        Content = root;
    }

    /// <summary>Grow with the text up to six lines, then let the ScrollView scroll. ScrollView does not size to content on GTK4.</summary>
    void OnComposerTextChanged()
    {
        long start = Stopwatch.GetTimestamp();
        ComposerPlaceholder.IsVisible = string.IsNullOrEmpty(Composer.Text);
        if (NativeAutoSize)
            return;
        double width = ComposerScroll.Width > 0 ? ComposerScroll.Width : 638;
        double wanted = ((IView)Composer).Measure(width, double.PositiveInfinity).Height;
        double height = Math.Clamp(wanted, EditorMinHeight, EditorMaxHeight);
        if (Math.Abs(ComposerScroll.HeightRequest - height) > 0.01)
            ComposerScroll.HeightRequest = height;
        AutoSizeCostMs.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    T Add<T>(string id, T view) where T : View
    {
        Design.SetId(view, id);
        Controls[id] = view;
        if (view is Button button)
            button.Clicked += (_, _) => Event?.Invoke($"clicked {id}");
        if (view is ContentButton content)
            content.Clicked += (_, _) => Event?.Invoke($"clicked {id}");
        return view;
    }

    static Button Text(string text, string kind, string family, double size)
    {
        var button = new Button { Text = text, FontFamily = family, FontSize = size, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Center };
        Chrome.SetKind(button, kind);
        return button;
    }

    static ContentButton Face(string kind, View content)
    {
        var button = new ContentButton { Content = content, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Center };
        Chrome.SetKind(button, kind);
        return button;
    }

    static Label Lbl(string text, string family, double size, string role) => new()
    {
        Text = text, FontFamily = family, FontSize = size, TextColor = Palette.Get(role), LineHeight = 1.45 / TextStyles.NaturalLineHeightEm,
        HeightRequest = size * 1.45, VerticalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.NoWrap,
    };

    static HorizontalStackLayout Row(double spacing, params View[] children)
    {
        var row = new HorizontalStackLayout { Spacing = spacing, InputTransparent = true, CascadeInputTransparent = true };
        foreach (var child in children)
            row.Add(child);
        return row;
    }

    static Path Icon(string svg, double size, double stroke, string role)
    {
        var path = new Path { Stroke = Palette.Get(role), VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center, InputTransparent = true };
        Spike.UI.Icon.SetSize(path, size);
        Spike.UI.Icon.SetStrokeWidth(path, stroke);
        Spike.UI.Icon.SetSvg(path, svg);
        return path;
    }

    static Path Chevron() => Icon("m6 9 6 6 6-6", 10, 3, "title-ink");

    static Border Kbd(string text) => new()
    {
        Stroke = Palette.Get("kbd-border"), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 4 }, BackgroundColor = Palette.Get("kbd-bg"),
        Padding = new Thickness(5, 3), VerticalOptions = LayoutOptions.Center, InputTransparent = true,
        Content = new Label { Text = text, FontFamily = "GeistMono400", FontSize = 11, TextColor = Palette.Get("kbd-ink"), HeightRequest = 11, VerticalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.NoWrap },
    };
}
