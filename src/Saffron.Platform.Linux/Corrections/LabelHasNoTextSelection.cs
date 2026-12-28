using System.Text;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Saffron.Contracts.Windowing;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// MAUI's <c>Label</c> has no text selection on any platform; GTK's label does. The head registers this
/// handler for the UI's selectable label type, and it turns native selection on. Not a backend bug: it stays
/// until MAUI has a selectable label. GTK selects a selectable label's whole text when Tab reaches it, and the time and memory that takes
/// grow with the square of its lines (2026-12-23, GTK 4.22: 2,000 lines 0.6 s and 0.1 GB; 8,000 lines 3.6 s and 1.9 GB, at each stop and
/// frame), so a label in the style class <c>no-selection</c> is not selectable, and no stop. One in the class <c>no-stop</c> (a cell of a reply's
/// table, feature 0041) is selectable and no stop either: it can take the focus, which copying needs, only from a press on it until the focus leaves.
/// A label whose text is part of a thread's selection (feature 0048) is of another type, <see cref="SelectionEndsWithItsLabel"/>: never selectable by itself, and a stop
/// that Tab comes to unless it is in the class <c>no-stop</c>.
/// The backend also aligns a label's text as one block, so the lines of a wrapped one stay at the left of it: each line follows the alignment here.
/// </summary>
public sealed class SelectableLabelHandler : LabelHandler
{
    /// <summary>Saffron.UI's <c>ControlClasses.NoSelection</c>; this project does not see Saffron.UI.</summary>
    public const string NoSelectionClass = "no-selection";

    /// <summary>Saffron.UI's <c>ControlClasses.NoStop</c>.</summary>
    public const string NoStopClass = "no-stop";

    // A key of its own: the mapper runs it when the handler is given its view, and never for a property.
    private const string NoStopKey = "SaffronNoStop";

    private static readonly OncePerInstance<Gtk.Widget> Passed = new();

    public static void Register()
    {
        Mapper.AppendToMapping(NoStopKey, (handler, label) =>
        {
            if (handler is SelectableLabelHandler && !IsPart(label) && IsPassed(label))
            {
                PassBy(handler.PlatformView);
            }
        });
        Mapper.AppendToMapping(nameof(Label.HorizontalTextAlignment), (handler, label) =>
        {
            if (handler is SelectableLabelHandler)
            {
                handler.PlatformView?.SetJustify(JustifyOf(label.HorizontalTextAlignment));
            }
        });
        Mapper.AppendToMapping(nameof(IPartOfSelection.SelectedPart), (handler, label) =>
        {
            if (handler is SelectableLabelHandler && label is IPartOfSelection { IsPartOfSelection: true } part && handler.PlatformView is { } native)
            {
                SelectionEndsWithItsLabel.Show(native, part.SelectedPart);
            }
        });
        RegisterSelection();
    }

    internal static Gtk.Justification JustifyOf(TextAlignment alignment) => alignment switch
    {
        TextAlignment.Center => Gtk.Justification.Center,
        TextAlignment.End => Gtk.Justification.Right,
        _ => Gtk.Justification.Left,
    };

    /// <summary>
    /// GTK measures a label that wraps by first wrapping it as narrow as it can be, a character to a line, and that several times over: half a second for a
    /// long table's cells. A cell is as large as Pango's own layout of it at the width asked for; nobody asks how narrow it could be. One that doesn't wrap is
    /// measured as any label is: a line of text has the height its style asks for.
    /// </summary>
    public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
    {
        if (PlatformView?.GetWrap() != true || !IsPassed(VirtualView) || PlatformView.GetLayout().Copy() is not { } layout)
        {
            return base.GetDesiredSize(widthConstraint, heightConstraint);
        }

        using (layout)
        {
            layout.SetWidth(!double.IsInfinity(widthConstraint) ? (int)(widthConstraint * Pango.Constants.SCALE) : -1);
            layout.GetPixelSize(out int width, out int height);
            return new Size(width, height);
        }
    }

    public override void Invoke(string command, object? args)
    {
        if (command == LineHeightsRequest.Command && args is LineHeightsRequest request)
        {
            request.Heights = PlatformView?.GetLayout().Copy() is { } layout ? LineHeights(layout, request.Width) : null;
            return;
        }

        if (command == TextPartBoxesRequest.Command && args is TextPartBoxesRequest parts)
        {
            parts.Boxes = PlatformView?.GetLayout().Copy() is { } layout ? LabelPartsCannotBePressed.Boxes(layout, parts.Width, parts.Parts) : null;
            return;
        }

        if (command == LetterAtRequest.Command && args is LetterAtRequest point)
        {
            if (PlatformView is { } label)
            {
                (point.Letter, point.On) = SelectionEndsWithItsLabel.LetterAt(label, point.X, point.Y);
            }

            return;
        }

        if (command == LetterPlaceRequest.Command && args is LetterPlaceRequest place)
        {
            place.Place = PlatformView is { } label ? SelectionEndsWithItsLabel.PlaceOf(label, place.Letter) : null;
            return;
        }

        base.Invoke(command, args);
    }

    /// <summary>The height of each line of <paramref name="layout"/>'s text, wrapped at <paramref name="width"/>: from where it starts to where the next does.</summary>
    internal static double[] LineHeights(Pango.Layout layout, double width)
    {
        using (layout)
        {
            layout.SetWidth((int)(width * Pango.Constants.SCALE));
            layout.GetSize(out _, out int whole);
            byte[] text = Encoding.UTF8.GetBytes(layout.GetText());
            List<double> tops = [];
            Pango.LayoutIter line = layout.GetIter();
            do
            {
                // The line's own top: what stands for a place in the text is lower, by half of what the line height adds.
                if (line.GetIndex() is var at && (at == 0 || text[at - 1] == '\n'))
                {
                    line.GetLineYrange(out int top, out _);
                    tops.Add(top);
                }
            }
            while (line.NextLine());

            tops.Add(whole);
            return [.. tops.Zip(tops.Skip(1), (top, next) => Math.Ceiling((next - top) / Pango.Constants.SCALE))];
        }
    }

    /// <summary>
    /// Keeps Tab from <paramref name="native"/> and what is in it, a label or a scroller, until it is pressed. Not by <c>focusable</c>: GTK's selectable label
    /// and its scroller answer Tab all the same, take no focus, and the keyboard is stuck before them.
    /// </summary>
    /// <param name="holdsStops">Whether there is a stop in it now, to which the keyboard must come through it; null for a label, which has none.</param>
    internal static void PassBy(Gtk.Widget? native, Func<bool>? holdsStops = null)
    {
        if (native is null || !Passed.TryClaim(native))
        {
            return;
        }

        native.SetCanFocus(false);
        Gtk.GestureClick press = Gtk.GestureClick.New();
        press.SetButton(0);
        press.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        press.OnPressed += (sender, _) => sender.GetWidget()?.SetCanFocus(true);
        native.AddController(press);
        Gtk.EventControllerFocus focus = Gtk.EventControllerFocus.New();
        focus.OnLeave += (sender, _) => sender.GetWidget()?.SetCanFocus(holdsStops?.Invoke() == true);
        native.AddController(focus);
    }

    private static void RegisterSelection() => Mapper.AppendToMapping(nameof(Label.Text), (handler, label) =>
    {
        if (handler is SelectableLabelHandler)
        {
            handler.PlatformView?.SetSelectable(!IsPart(label) && (label is not Label { StyleClass: { } classes } || !classes.Contains(NoSelectionClass)));
        }
    });

    private static bool IsPart(ILabel? label) => label is IPartOfSelection { IsPartOfSelection: true };

    private static bool IsPassed(ILabel? label) => label is Label { StyleClass: { } classes } && classes.Contains(NoStopClass);

    protected override Gtk.Label CreatePlatformView() => (IsPart(VirtualView) ? SelectionEndsWithItsLabel.New() : null) ?? base.CreatePlatformView();

    protected override void ConnectHandler(Gtk.Label platformView)
    {
        base.ConnectHandler(platformView);
        if (!IsPart(VirtualView))
        {
            platformView.SetSelectable(true);
            return;
        }

        if (!IsPassed(VirtualView))
        {
            platformView.SetFocusable(true);
            platformView.AddCssClass(Input.ContainersAreNotKeyboardStops.CssClass);
        }
    }
}
