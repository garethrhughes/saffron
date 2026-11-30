using Microsoft.Maui;

namespace Saffron.UI.Design;

/// <summary>
/// Every dimension the shell uses, copied from the frames' inline styles and never typed into a component
/// (ADR 0015). Units are CSS pixels, which are MAUI units at 100% scale. Fractional values stay fractional.
/// Sources: docs/design/Main.dc.html and docs/design/DELTA-2026-11-30-top-bar.md.
/// </summary>
public static class Metrics
{
    /// <summary>Opacity of a status or decorative mark that is fully drawn.</summary>
    public const double Opaque = 1;

    /// <summary>CSS <c>border-radius: 999px</c>: fully rounded ends, whatever the element's size.</summary>
    public const double FullyRounded = 999;

    public static class Window
    {
        /// <summary>The design size of every frame.</summary>
        public const double DesignWidth = 1440;
        public const double DesignHeight = 900;

        /// <summary>
        /// Corner radius of the window's own frame where the app draws it (Linux). The delta leaves "whether
        /// the window has rounded corners" undecided, so this one value is provisional: an open design
        /// question. A maximised or tiled window is always square.
        /// </summary>
        public const double CornerRadius = 10;
    }

    /// <summary>The 44px bar across the top of every screen (delta, sections 1 to 3).</summary>
    public static class TopBar
    {
        public const double Height = 44;
        public const double PaddingHorizontal = 12;
        public const double ItemGap = 12;

        public const double ToggleSize = 28;
        public const double ToggleRadius = 6;
        public const double ToggleIconSize = 15;
        public const double ToggleIconStroke = 2;
        public const double IconOpacity = 0.75;

        /// <summary>The app mark keeps the old pane glyph's box, so the measured positions still hold.</summary>
        public const double MarkSize = 19;

        /// <summary>The mark's geometry (delta, section 8) is on a 64 by 64 grid.</summary>
        public const double MarkViewBox = 64;

        /// <summary>The side petals are the centre petal turned this far each way about the pivot.</summary>
        public const double MarkSidePetalRotation = 30;
        public const double MarkPivotX = 32;
        public const double MarkPivotY = 56;

        /// <summary>The threads' stroke, in grid units.</summary>
        public const double MarkThreadStroke = 3.5;
        public const double MarkNameGap = 8;

        public const double CommandFieldHeight = 28;
        public const double CommandFieldMaxWidth = 440;
        public const double CommandFieldRadius = 8;
        public const double CommandFieldBorder = 1;
        public const double CommandFieldPaddingHorizontal = 10;
        public const double CommandFieldGap = 8;
        public const double SearchIconSize = 14;
        public const double SearchIconStroke = 2.4;
        public const double CommandLabelOpacity = 0.8;
        public const double ShortcutOpacity = 0.7;

        public const double PillPaddingHorizontal = 10;
        public const double PillPaddingVertical = 4;
        public const double PillGap = 6;
        public const double PillDiamondSize = 7;
        public const double PillDiamondRadius = 1;
        public const double PillDiamondRotation = 45;

        /// <summary>Linux (GTK style): three round buttons at the far right.</summary>
        public const double WindowButtonSize = 24;
        public const double WindowButtonGap = 8;
        public const double WindowButtonGlyphSize = 10;
        public const double WindowButtonGlyphStroke = 1;
        public const double WindowButtonGlyphViewBox = 10;
        public const double WindowControlsLeadingMargin = 6;

        public static readonly Thickness Padding = new(PaddingHorizontal, 0);
        public static readonly Thickness CommandFieldPadding = new(CommandFieldPaddingHorizontal, 0);
        public static readonly Thickness PillPadding = new(PillPaddingHorizontal, PillPaddingVertical);
        public static readonly Thickness WindowControlsMargin = new(WindowControlsLeadingMargin, 0, 0, 0);
    }

    public static class Rail
    {
        public const double Width = 56;
        public const double PaddingVertical = 12;
        public const double ItemGap = 4;
        public const double ButtonSize = 38;
        public const double ButtonRadius = 10;
        public const double IconSize = 18;
        public const double IconStroke = 2;
        public const double NewThreadIconStroke = 2.5;
        public const double NewThreadBottomMargin = 8;

        /// <summary>The selected destination's bar: 3 by 20 at the rail's left edge, 9 below the button's top.</summary>
        public const double IndicatorWidth = 3;
        public const double IndicatorHeight = 20;
        public const double IndicatorRadius = 3;
        public const double IndicatorTop = 9;

        public const double AvatarSize = 30;

        public static readonly Thickness Padding = new(0, PaddingVertical);
        public static readonly Thickness NewThreadMargin = new(0, 0, 0, NewThreadBottomMargin);
        public static readonly Thickness IndicatorMargin = new(0, IndicatorTop, 0, 0);
        public static readonly CornerRadius IndicatorCorners = new(0, IndicatorRadius, 0, IndicatorRadius);
    }

    public static class SidePanel
    {
        public const double Width = 248;
        public const double BorderWidth = 1;
        public const double TitlePaddingHorizontal = 16;
        public const double TitlePaddingTop = 16;
        public const double TitlePaddingBottom = 10;
        public const double ListPaddingHorizontal = 8;
        public const double ListPaddingBottom = 12;
        public const double ListGap = 2;
        public const double RowRadius = 7;
        public const double RowPaddingHorizontal = 9;
        public const double RowPaddingVertical = 6;
        public const double RowGap = 8;
        public const double ChildRowIndent = 31;
        public const double RowIconSize = 14;
        public const double RowIconStroke = 2;
        public const double FirstSectionLabelMarginTop = 6;
        public const double SectionLabelMarginTop = 14;
        public const double SectionLabelMarginBottom = 4;
        public const double FooterPaddingVertical = 10;
        public const double FooterPaddingHorizontal = 16;
        public const double StatusDotSize = 8;
        public const double NeedsYouDiamondSize = 7;
        public const double WaitingRingStroke = 1.5;
        public const double DoneTickSize = 12;
        public const double DoneTickStroke = 3;

        public static readonly Thickness TitleMargin = new(TitlePaddingHorizontal, TitlePaddingTop, TitlePaddingHorizontal, TitlePaddingBottom);
    }

    public static class ThreadHeader
    {
        public const double PaddingVertical = 12;
        public const double PaddingHorizontal = 20;
        public const double Gap = 12;
        public const double BorderWidth = 1;
        public const double BranchPillPaddingVertical = 3;
        public const double BranchPillPaddingHorizontal = 9;
        public const double BranchPillGap = 6;
        public const double BranchIconSize = 11;
        public const double BranchIconStroke = 2.5;
        public const double ButtonRadius = 8;
        public const double ButtonBorder = 1;
        public const double PauseButtonPaddingVertical = 6;
        public const double PauseButtonPaddingHorizontal = 12;
        public const double ToggleButtonPaddingVertical = 5;
        public const double ToggleButtonPaddingHorizontal = 10;
        public const double ToggleButtonGap = 8;
        public const double KeyCapPaddingVertical = 3;
        public const double KeyCapPaddingHorizontal = 5;
        public const double KeyCapRadius = 4;
        public const double KeyCapBorder = 1;
    }

    public static class Composer
    {
        public const double OuterPaddingTop = 8;
        public const double OuterPaddingHorizontal = 24;
        public const double OuterPaddingBottom = 16;
        public const double Radius = 12;
        public const double Border = 1;
        public const double PaddingTop = 12;
        public const double PaddingHorizontal = 14;
        public const double PaddingBottom = 10;
        public const double Gap = 10;
        public const double ChipGap = 8;
        public const double ChipRadius = 8;
        public const double ChipBorder = 1;
        public const double ChipPaddingVertical = 4;
        public const double ChipPaddingHorizontal = 9;
        public const double ChipInnerGap = 6;
        public const double ChevronSize = 10;
        public const double ChevronStroke = 3;
        public const double HintGap = 6;
        public const double SendButtonSize = 30;
        public const double SendButtonRadius = 8;
        public const double SendIconSize = 14;
        public const double SendIconStroke = 2.5;
    }
}
