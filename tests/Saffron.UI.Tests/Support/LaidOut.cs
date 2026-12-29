using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Windowing;
using Saffron.UI.Design;

namespace Saffron.UI.Tests.Support;

/// <summary>
/// Lays out a view tree without a platform: every element gets a handler that measures a layout by its own layout manager,
/// a label as <see cref="CharacterWidth"/> per character and <see cref="LineHeight"/> high, and anything else by its size
/// requests. The sizes are stand-ins; what a test reads is where the layout puts the parts against each other.
/// </summary>
internal static class LaidOut
{
    public const double CharacterWidth = 7;
    public const double LineHeight = 16;

    /// <summary>What a line has over its letters, and under them: as in GTK, a point just beside a letter is still in its line.</summary>
    public const double LineGap = 2;

    /// <summary>One in a smaller font than the rest of its line, as code in a sentence: its place is lower, and not as high.</summary>
    public const char SmallLetter = 'ₓ';

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Layout, List<View>> Orders = [];

    /// <summary>Gives every element under <paramref name="root"/>, and the root, a stand-in handler.</summary>
    /// <param name="focused">Told of each element that asks for the keyboard's focus.</param>
    /// <param name="lineHeights">What the platform says of the lines of a label at a width (<see cref="LineHeightsRequest"/>); none where it can't say.</param>
    /// <param name="letters">How large the letters are, for a test in which it matters that one is wider than another.</param>
    public static void Attach(View root, Action<VisualElement>? focused = null, Func<Label, double, IReadOnlyList<double>>? lineHeights = null, Letters? letters = null)
    {
        lock (Attaching)
        {
            AttachAll(root, focused, lineHeights, letters);
        }
    }

    /// <summary>
    /// Tells <paramref name="element"/> of its platform. An entry that gets one listens to the application's theme, whose list of listeners is not made for more
    /// than one thread, and the test classes, which run side by side, share one application (<see cref="PopoverHeightTests.Prepare"/>).
    /// </summary>
    public static void Attach(VisualElement element, IViewHandler platform)
    {
        lock (Attaching)
        {
            element.Handler = platform;
        }
    }

    private static readonly Lock Attaching = new();

    private static void AttachAll(View root, Action<VisualElement>? focused, Func<Label, double, IReadOnlyList<double>>? lineHeights, Letters? letters)
    {
        foreach (VisualElement element in ((IVisualTreeElement)root).GetVisualTreeDescendants().OfType<VisualElement>().Prepend(root).Distinct())
        {
            element.Handler ??= new StandInHandler { Focused = focused, LineHeights = lineHeights, Letters = letters };
        }
    }

    /// <summary>How often <paramref name="view"/> has told its platform that it is to be measured again.</summary>
    public static int MeasuresAsked(View view) => ((StandInHandler)view.Handler!).MeasuresAsked;

    /// <summary>The views of <paramref name="layout"/> in the order a platform has them: as they were added, but for those that asked for another place.</summary>
    public static IReadOnlyList<View> ReadOrder(Layout layout)
    {
        List<View> order = Orders.GetOrCreateValue(layout);
        order.RemoveAll(view => !layout.Children.Contains(view));
        order.AddRange(layout.Children.OfType<View>().Except(order).ToArray());
        return order;
    }

    private static void Put(View view, View? next)
    {
        List<View> order = (List<View>)ReadOrder((Layout)view.Parent);
        order.Remove(view);
        order.Insert(next is null ? order.Count : order.IndexOf(next), view);
    }

    /// <summary>The right edge of <paramref name="element"/> in <paramref name="root"/>'s space, from the frames the layout gave.</summary>
    public static double RightIn(VisualElement element, VisualElement root)
    {
        double x = element.Frame.Right;
        for (Element? at = element.Parent; at is VisualElement parent && !ReferenceEquals(parent, root); at = parent.Parent)
        {
            x += parent.Frame.X;
        }

        return x;
    }

    /// <summary>A font's letters: how wide each is, and how high a line of them.</summary>
    public sealed record Letters(Func<char, double> Width, double Line)
    {
        /// <summary>Geist at the 13 of a dialog's words, as GTK draws it: 39 of its widest letters fill 456, and a line is 19 high.</summary>
        public static Letters Geist13 { get; } = new(letter => letter is 'm' or 'w' or 'M' or 'W' ? 11.7 : 7, 19);

        /// <summary>The size of <paramref name="text"/> broken at any letter to fit <paramref name="within"/>.</summary>
        public Size Of(string text, double within)
        {
            (double most, int lines, double at) = (0, 1, 0);
            foreach (char letter in text)
            {
                if (letter == '\n' || (at > 0 && at + Width(letter) > within))
                {
                    (lines, at) = (lines + 1, 0);
                }

                at += letter == '\n' ? 0 : Width(letter);
                most = Math.Max(most, at);
            }

            return new Size(most, lines * Line);
        }
    }

    private static string TextOf(Label label) => label.FormattedText is { } formatted ? string.Concat(formatted.Spans.Select(span => span.Text)) : label.Text ?? string.Empty;

    private sealed class StandInHandler : IViewHandler
    {
        public Letters? Letters { get; init; }

        public Action<VisualElement>? Focused { get; init; }

        public Func<Label, double, IReadOnlyList<double>>? LineHeights { get; init; }

        public int MeasuresAsked { get; private set; }

        public bool HasContainer { get; set; }

        public object? ContainerView => null;

        public IView? VirtualView { get; private set; }

        IElement? IElementHandler.VirtualView => VirtualView;

        public object? PlatformView => null;

        public IMauiContext? MauiContext { get; private set; }

        public Size GetDesiredSize(double widthConstraint, double heightConstraint) => VirtualView switch
        {
            ICrossPlatformLayout layout => Requested(layout, (IView)layout, widthConstraint, heightConstraint),
            Button button when Letters is { } words => words.Of(button.Text ?? string.Empty, double.PositiveInfinity) + new Size(Metrics.TextButton.Padding.HorizontalThickness + (2 * Metrics.TextButton.Border), Metrics.TextButton.Padding.VerticalThickness + (2 * Metrics.TextButton.Border)),
            Label label when Letters is { } letters => letters.Of(TextOf(label), label.LineBreakMode is LineBreakMode.WordWrap or LineBreakMode.CharacterWrap && widthConstraint > 0 ? widthConstraint : double.PositiveInfinity),
            Label { LineBreakMode: LineBreakMode.WordWrap or LineBreakMode.CharacterWrap } label => Wrapped(label, widthConstraint),
            Label label => Lines(label),
            IView view => new Size(Asked(view.Width), Asked(view.Height)),
            _ => Size.Zero,
        };

        // A view that asks for a size has it, whatever is in it: a scroll view that is lower than what it scrolls.
        private static Size Requested(ICrossPlatformLayout layout, IView view, double widthConstraint, double heightConstraint)
        {
            double width = double.IsNaN(view.Width) ? widthConstraint : view.Width;
            Size size = layout.CrossPlatformMeasure(width, heightConstraint);
            return new Size(double.IsNaN(view.Width) ? size.Width : view.Width, double.IsNaN(view.Height) ? size.Height : view.Height);
        }

        private static double Asked(double size) => double.IsNaN(size) ? 0 : Math.Max(0, size);

        private static Size Lines(Label label)
        {
            string[] lines = TextOf(label).Split('\n');
            return new Size(lines.Max(line => line.Length) * CharacterWidth, lines.Length * LineHeight);
        }

        // A label that wraps takes as many lines as its text needs at the width it is given.
        private static Size Wrapped(Label label, double widthConstraint)
        {
            (double wide, double high) = Lines(label);
            if (double.IsInfinity(widthConstraint) || widthConstraint <= 0 || wide <= widthConstraint)
            {
                return new Size(wide, high);
            }

            return new Size(widthConstraint, Math.Ceiling(wide / widthConstraint) * LineHeight);
        }

        public void PlatformArrange(Rect frame)
        {
            if (VirtualView is ICrossPlatformLayout layout)
            {
                layout.CrossPlatformArrange(new Rect(Point.Zero, frame.Size));
            }
        }

        public void SetMauiContext(IMauiContext mauiContext) => MauiContext = mauiContext;

        public void SetVirtualView(IElement view) => VirtualView = (IView)view;

        public void UpdateValue(string property)
        {
        }

        public void Invoke(string command, object? args = null)
        {
            // A view added to a layout that has a handler gets one, as a platform's layout handler gives it.
            if (args is Microsoft.Maui.Handlers.LayoutHandlerUpdate { View: View added })
            {
                Attach(added, Focused, LineHeights, Letters);
            }

            if (command == nameof(IView.InvalidateMeasure))
            {
                MeasuresAsked++;
            }

            if (command == LineHeightsRequest.Command && args is LineHeightsRequest lines)
            {
                lines.Heights = LineHeights?.Invoke((Label)VirtualView!, lines.Width);
            }

            if (command == SiblingOrder.Command && args is SiblingOrder place)
            {
                Put((View)VirtualView!, (View?)place.Next);
            }

            if (command == LetterAtRequest.Command && args is LetterAtRequest letter)
            {
                AnswerLetter(letter);
            }

            if (command == LetterPlaceRequest.Command && args is LetterPlaceRequest asked)
            {
                List<(int Start, int Length)> letters = LettersOf((Label)VirtualView!);
                int line = letters.FindLastIndex(one => one.Start <= asked.Letter);
                double smaller = TextOf((Label)VirtualView!).ElementAtOrDefault(asked.Letter) == SmallLetter ? LineGap : 0;
                asked.Place = new TextPartBox((asked.Letter - letters[line].Start) * CharacterWidth, (line * LineHeight) + LineGap + smaller, 1, LineHeight - (2 * LineGap) - (1.5 * smaller));
            }

            if (command == TextPartBoxesRequest.Command && args is TextPartBoxesRequest boxes)
            {
                // Of each part, what is on its first line.
                int fits = (int)Math.Max(1, boxes.Width / CharacterWidth);
                boxes.Lasts = [.. boxes.Parts.Select(part => (part, last: part.Start + part.Length - 1)).Select(end => new TextPartBox(
                    Math.Max(end.part.Start, end.last / fits * fits) % fits * CharacterWidth, end.last / fits * LineHeight, (end.last - Math.Max(end.part.Start, end.last / fits * fits) + 1) * CharacterWidth, LineHeight))];
                boxes.Boxes = [.. boxes.Parts.Select(part => new TextPartBox(part.Start % fits * CharacterWidth, part.Start / fits * LineHeight, Math.Min(part.Length, fits - (part.Start % fits)) * CharacterWidth, LineHeight))];
            }

            // A focus request waits for an answer: the stand-in takes the focus.
            if (args is FocusRequest request)
            {
                Focused?.Invoke((VisualElement)VirtualView!);
                request.TrySetResult(true);
            }
        }

        private void AnswerLetter(LetterAtRequest asked)
        {
            List<(int Start, int Length)> lines = LettersOf((Label)VirtualView!);
            (int start, int length) = lines[Math.Clamp((int)(asked.Y / LineHeight), 0, lines.Count - 1)];
            asked.Letter = start + (int)Math.Clamp(Math.Round(asked.X / CharacterWidth), 0, length);
            int on = (int)Math.Floor(asked.X / CharacterWidth);
            asked.On = on >= 0 && on < length ? start + on : -1;
        }

        // The lines of a label as wide as it is now: broken at its line ends, and at any letter where it wraps.
        private static List<(int Start, int Length)> LettersOf(Label label)
        {
            int fits = label.LineBreakMode is LineBreakMode.WordWrap or LineBreakMode.CharacterWrap ? Math.Max(1, (int)(label.Width / CharacterWidth)) : int.MaxValue;
            List<(int, int)> lines = [];
            int start = 0;
            foreach (string line in TextOf(label).Split('\n'))
            {
                int at = 0;
                do
                {
                    int length = Math.Min(fits, line.Length - at);
                    lines.Add((start + at, length));
                    at += length;
                }
                while (at < line.Length);
                start += line.Length + 1;
            }

            return lines;
        }

        public void DisconnectHandler() => VirtualView = null;
    }
}
