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

        /// <summary>The frames disagree: WsNew gives the marks a 2px side margin, Main gives none. One pixel is within tolerance of both.</summary>
        public const double MarkSideMargin = 1;

        /// <summary>The needs-you diamond is a 7px square turned 45 degrees: its drawn box is its diagonal.</summary>
        public const double DiamondBox = 10;

        public static readonly Thickness TitleMargin = new(TitlePaddingHorizontal, TitlePaddingTop, TitlePaddingHorizontal, TitlePaddingBottom);
        public static readonly Thickness ListPadding = new(ListPaddingHorizontal, 0, ListPaddingHorizontal, ListPaddingBottom);
        public static readonly Thickness RowPadding = new(RowPaddingHorizontal, RowPaddingVertical);
        public static readonly Thickness ChildRowPadding = new(ChildRowIndent, RowPaddingVertical, RowPaddingHorizontal, RowPaddingVertical);
        public static readonly Thickness FirstSectionLabelMargin = new(RowPaddingHorizontal, FirstSectionLabelMarginTop, RowPaddingHorizontal, SectionLabelMarginBottom);
        public static readonly Thickness SectionLabelMargin = new(RowPaddingHorizontal, SectionLabelMarginTop, RowPaddingHorizontal, SectionLabelMarginBottom);
        public static readonly Thickness FooterPadding = new(FooterPaddingHorizontal, FooterPaddingVertical);
        public static readonly Thickness MarkMargin = new(MarkSideMargin, 0);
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

        /// <summary>The ⋯ button (ThreadSingle): 30 square, radius 8, the 16px dots at stroke 2.4.</summary>
        public const double MoreButtonSize = 30;
        public const double MoreIconSize = 16;
        public const double MoreIconStroke = 2.4;

        /// <summary>The header's row is as tall as its tallest button even when it holds none (WsNew: 56 with the border).</summary>
        public const double ContentMinHeight = 31;

        public static readonly Thickness Padding = new(PaddingHorizontal, PaddingVertical);
        public static readonly Thickness LocationPillPadding = new(BranchPillPaddingHorizontal, BranchPillPaddingVertical);

        public static readonly Thickness KeyCapPadding = new(KeyCapPaddingHorizontal, KeyCapPaddingVertical);

        /// <summary>Diff and Terminal (Main.dc.html lines 107 and 108): padding 5 10 inside a 1px border.</summary>
        public static readonly Thickness ToggleButtonPadding = new(ToggleButtonPaddingHorizontal, ToggleButtonPaddingVertical);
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

        /// <summary>WsNew: the return icon in the key cap beside Start thread, 11 px at stroke 2.2 (delta 2026-12-01, item 3).</summary>
        public const double ReturnIconSize = 11;
        public const double ReturnIconStroke = 2.2;

        /// <summary>The new-thread form (WsNew): a wider top padding and gap, a 64px input, and a row under the box.</summary>
        public const double NewThreadMaxWidth = 820;
        public const double NewThreadPaddingTop = 14;
        public const double NewThreadGap = 12;
        public const double NewThreadInputMinHeight = 68;
        public const double NewThreadOuterGap = 8;
        public const double UnderRowPaddingHorizontal = 4;

        /// <summary>The reply form's input is one line of 14px text, 22.5 in the frame, and grows to six lines (spike S6).</summary>
        public const double ReplyInputMinHeight = 22.5;
        public const double InputMaxHeight = 123.8;

        /// <summary>The text view's own inset, which the frame's textarea has as its 2px padding.</summary>
        public const double InputInsetVertical = 2;
        public const double InputInsetHorizontal = 2;

        /// <summary>PLACEHOLDER: the scroll bar the input shows at its maximum height is not drawn in any frame.</summary>
        public const double ScrollBarWidth = 6;
        public const double ScrollBarRadius = 3;

        public static readonly Thickness OuterPadding = new(OuterPaddingHorizontal, OuterPaddingTop, OuterPaddingHorizontal, OuterPaddingBottom);
        public static readonly Thickness ReplyPadding = new(PaddingHorizontal, PaddingTop, PaddingHorizontal, PaddingBottom);
        public static readonly Thickness NewThreadPadding = new(PaddingHorizontal, NewThreadPaddingTop, PaddingHorizontal, PaddingBottom);
        public static readonly Thickness ChipPadding = new(ChipPaddingHorizontal, ChipPaddingVertical);
        public static readonly Thickness UnderRowPadding = new(UnderRowPaddingHorizontal, 0);
    }

    /// <summary>
    /// PLACEHOLDER (DQ-48): the list a chip under the composer opens, which no frame draws. Feature 0004, section 9.2:
    /// the raised surface, a 1px border, radius 8, padding 4, items 13px with padding 6 10, the current one with a
    /// check, the base list scrolling at 320. The width cap, the check's size and the gap under the chip are the
    /// smallest that read; replace them when the designer draws it.
    /// </summary>
    public static class ChipMenu
    {
        public const double Radius = 8;
        public const double Border = 1;
        public const double Padding = 4;
        public const double ItemPaddingVertical = 6;
        public const double ItemPaddingHorizontal = 10;
        public const double ItemRadius = 6;
        public const double ItemGap = 8;
        public const double MaxHeight = 320;
        public const double MaxWidth = 360;
        public const double CheckSize = 12;
        public const double CheckStroke = 3;
        public const double GapUnderChip = 4;

        public static readonly Thickness ItemPadding = new(ItemPaddingHorizontal, ItemPaddingVertical);
    }

    /// <summary>The 28px mark and one line in the middle of an empty thread (WsNew).</summary>
    public static class EmptyState
    {
        public const double MarkSize = 28;
        public const double MarkStroke = 1.5;
        public const double Gap = 8;
        public const double Padding = 24;
    }

    /// <summary>The transcript (Main, section "Thread").</summary>
    public static class Transcript
    {
        public const double PaddingTop = 20;
        public const double PaddingHorizontal = 24;
        public const double PaddingBottom = 8;
        public const double RowGap = 14;
        public const double ListItemGap = 4;
        public const double ListIndent = 22;
        public const double BubbleMaxWidthFraction = 0.78;
        public const double BubbleRadius = 10;
        public const double BubbleBorder = 1;
        public const double BubblePaddingVertical = 10;
        public const double BubblePaddingHorizontal = 14;
        public const double InlineCodeSize = 12.5;
        public const double ErrorGap = 8;

        /// <summary>A row not yet measured is assumed this tall: a paragraph of two or three lines.</summary>
        public const double RowEstimate = 60;

        /// <summary>Rows are realised this far above and below what is in view (spike S2).</summary>
        public const double Overscan = 300;

        public static readonly Thickness BubblePadding = new(BubblePaddingHorizontal, BubblePaddingVertical);
        public static readonly Thickness RowPadding = new(PaddingHorizontal, 0, PaddingHorizontal, RowGap);
        public static readonly Thickness ListItemPadding = new(PaddingHorizontal, 0, PaddingHorizontal, ListItemGap);
        public static readonly Thickness ListPadding = new(0, PaddingTop, 0, 0);
    }

    /// <summary>
    /// The tool box (Main lines 163 to 169, WsFailed lines 88 to 90): consecutive tool calls share one box, 1px
    /// border, radius 10, term-bg, padding 10 by 14, rows 3 apart, Geist Mono 12.5 at line height 1.6. Each
    /// call is its own fixed-height row of the virtual list (feature 0002, section 6.2).
    /// </summary>
    public static class ToolBox
    {
        public const double Border = 1;
        public const double Radius = 10;
        public const double PaddingVertical = 10;
        public const double PaddingHorizontal = 14;
        public const double Gap = 3;

        /// <summary>12.5px at line height 1.6.</summary>
        public const double LineHeight = 20;
        public const double NameColumn = 40;
        public const double ColumnGap = 12;

        /// <summary>From the box's outer edge to its text: the border and the padding.</summary>
        public const double Inset = Border + PaddingVertical;
        public const double SideInset = Border + PaddingHorizontal;
    }

    /// <summary>The failure card (WsFailed lines 91 to 99): 1px danger border, radius 10, padding 14, gap 10.</summary>
    public static class FailureCard
    {
        public const double Border = 1;
        public const double Radius = 10;
        public const double Padding = 14;
        public const double Gap = 10;
        public const double TitleGap = 10;
        public const double ButtonGap = 8;

        /// <summary>Retry from here: no border, radius 8, padding 7 by 12, 13px semibold on the primary fill.</summary>
        public const double PrimaryRadius = 8;
        public const double PrimaryPaddingVertical = 7;
        public const double PrimaryPaddingHorizontal = 12;

        public static readonly Thickness PrimaryPadding = new(PrimaryPaddingHorizontal, PrimaryPaddingVertical);
    }

    /// <summary>
    /// The approval card (WsApproval lines 94 to 103; feature 0003, section 6.2): 1px accent border, radius 10, padding
    /// 14, gap 10; the command in a term-bg box; Allow once as Retry from here, Always allow and Deny raised; the filler.
    /// </summary>
    public static class ApprovalCard
    {
        public const double Border = 1;
        public const double Radius = 10;
        public const double Padding = 14;
        public const double Gap = 10;
        public const double TitleGap = 10;

        /// <summary>The frame's diamond is a 7px square with a 2px margin each side: an 11px slot for the mark's 10px box.</summary>
        public const double MarkSideMargin = 2;
        public const double MarkSlot = Marks.Diamond + (2 * MarkSideMargin);

        public const double CommandRadius = 8;
        public const double CommandPaddingVertical = 8;
        public const double CommandPaddingHorizontal = 12;

        public const double ButtonGap = 8;

        /// <summary>Always allow and Deny: 1px border, radius 8, padding 6 by 12, on the raised surface.</summary>
        public const double RaisedBorder = 1;
        public const double RaisedRadius = 8;
        public const double RaisedPaddingVertical = 6;
        public const double RaisedPaddingHorizontal = 12;

        /// <summary>Always allow's words, in Geist Mono at 12px.</summary>
        public const double OfferWordsSize = 12;

        /// <summary>"The agent is paused": flex 1, at least 120 wide, right-aligned.</summary>
        public const double PausedMinWidth = 120;

        public static readonly Thickness MarkMargin = new((MarkSlot - SidePanel.DiamondBox) / 2, 0);
        public static readonly Thickness CommandPadding = new(CommandPaddingHorizontal, CommandPaddingVertical);
        public static readonly Thickness RaisedPadding = new(RaisedPaddingHorizontal, RaisedPaddingVertical);
    }

    /// <summary>PLACEHOLDER (DQ-33): the compact "Retried" row: a caption and the note, 8 apart.</summary>
    public static class RetriedRow
    {
        public const double Gap = 8;
    }

    /// <summary>
    /// The Events view of the right-hand panel (DQ-16, docs/design/ThreadSingle.dc.html, aside "Events"): rows 30 high,
    /// 16 in from the panel's edges, the seq, the time, the kind and the fields 10 apart, all Geist Mono 12; a filter
    /// field 16 in, 10 above the list.
    /// </summary>
    public static class EventLog
    {
        public const double RowHeight = 30;
        public const double RowPaddingHorizontal = 16;
        public const double ColumnGap = 10;

        /// <summary>
        /// PLACEHOLDER: the frame's seq column is 22, which holds two digits; a thread has hundreds of events, so the
        /// column holds five (Geist Mono 12 is 7.2 a character). A question for the designer.
        /// </summary>
        public const double SeqColumn = 36;
        public const double TimeColumn = 62;

        /// <summary>The frame draws 108 (the answer says 120, which is 108 and most of the gap after it).</summary>
        public const double KindColumn = 108;
        public const double BorderWidth = 1;

        public const double FilterPaddingBottom = 10;
        public const double FilterFieldPaddingVertical = 6;
        public const double FilterFieldPaddingHorizontal = 10;
        public const double FilterFieldRadius = 8;
        public const double FilterFieldBorder = 1;
        public const double FilterIconSize = 13;
        public const double FilterIconStroke = 2;
        public const double FilterIconGap = 8;

        public static readonly Thickness RowPadding = new(RowPaddingHorizontal, 0);
        public static readonly Thickness FilterPadding = new(DiffPanel.HeaderPaddingHorizontal, 0, DiffPanel.HeaderPaddingHorizontal, FilterPaddingBottom);
        public static readonly Thickness FilterFieldPadding = new(FilterFieldPaddingHorizontal, FilterFieldPaddingVertical);
    }

    /// <summary>
    /// The Changes panel beside a thread (docs/design/Main.dc.html lines 189 to 218; feature 0005, section 10.1).
    /// </summary>
    public static class DiffPanel
    {
        /// <summary>The panel's width, its 1px left border included (line 189: box-sizing border-box).</summary>
        public const double Width = 420;
        public const double BorderWidth = 1;

        /// <summary>
        /// PROVISIONAL (DQ-71): the frame draws the panel at 1440 wide only. In a narrower window it gives way before
        /// the thread does: never narrower than this, and the thread column keeps <see cref="ThreadMinimumWidth"/>.
        /// </summary>
        public const double MinimumWidth = 300;
        public const double ThreadMinimumWidth = 356;

        public const double HeaderPaddingVertical = 12;
        public const double HeaderPaddingHorizontal = 16;
        public const double HeaderGap = 10;

        // The markup says 2 and the reference's own boxes say 1.5 (This round ends at 1329, Whole thread starts at 1330.5;
        // DQ-79). Text is placed on whole pixels here, so the labels are 77 and 92 wide for the reference's 76.5 and
        // 91.5: with a gap of 1 the group is 174 wide at 1250, This round at 1252 and Whole thread at 1330, each within
        // 1 px of its box; with 2 the group was 175 at 1249 and two boxes were off by 1.5 (review R4 of slice 2d).
        public const double ScopeGap = 1;
        public const double ScopeRadius = 8;
        public const double ScopePaddingAll = 2;
        public const double ScopeButtonRadius = 6;
        public const double ScopeButtonPaddingVertical = 3;
        public const double ScopeButtonPaddingHorizontal = 9;

        public const double FileListPaddingHorizontal = 8;
        public const double FileListPaddingBottom = 10;
        public const double FileGap = 2;
        public const double FileRowRadius = 7;
        public const double FileRowPaddingVertical = 5;
        public const double FileRowPaddingHorizontal = 8;
        public const double FileRowGap = 8;
        public const double FileMarkWidth = 12;

        /// <summary>A row is its 12px text at the inherited 1.45 line height and its padding: 27.4.</summary>
        public const double FileRowHeight = (12 * 1.45) + (2 * FileRowPaddingVertical);

        /// <summary>What a row takes in the list: itself and the gap under it.</summary>
        public const double FileRowSlot = FileRowHeight + FileGap;

        public const double DiffPaddingVertical = 10;
        public const double DiffLinePaddingHorizontal = 16;

        /// <summary>A diff line: 12px at line height 1.7 (line 202). 20.4, not rounded.</summary>
        public const double DiffLineHeight = 12 * 1.7;

        /// <summary>PLACEHOLDER (DQ-67, DQ-73): a state sentence in the diff area, and the lines above and under the file list.</summary>
        public const double SentencePaddingVertical = 10;
        public const double SentencePaddingHorizontal = 16;
        public const double NoteGap = 2;

        public static readonly Thickness HeaderPadding = new(HeaderPaddingHorizontal, HeaderPaddingVertical);
        public static readonly Thickness ScopePadding = new(ScopePaddingAll);
        public static readonly Thickness ScopeButtonPadding = new(ScopeButtonPaddingHorizontal, ScopeButtonPaddingVertical);

        /// <summary>The list's side padding. Its 10px foot is under the last row's gap, so the margin there is 8.</summary>
        public static readonly Thickness FileListMargin = new(FileListPaddingHorizontal, 0, FileListPaddingHorizontal, FileListPaddingBottom - FileGap);
        public static readonly Thickness FileRowPadding = new(FileRowPaddingHorizontal, FileRowPaddingVertical);
        public static readonly Thickness FileRowMargin = new(0, 0, 0, FileGap);
        /// <summary>
        /// A line's 16px padding (line 203). Only the left is space: the frame's overflow cuts a long line at the row's
        /// edge, through the right padding, so the text is given the row's width from the left padding on.
        /// </summary>
        public static readonly Thickness DiffLineInset = new(DiffLinePaddingHorizontal, 0, 0, 0);
        public static readonly Thickness SentencePadding = new(SentencePaddingHorizontal, SentencePaddingVertical);
        public static readonly Thickness StatusPadding = new(HeaderPaddingHorizontal, 0, HeaderPaddingHorizontal, FileListPaddingBottom);
        public static readonly Thickness NotesPadding = new(HeaderPaddingHorizontal, 0, HeaderPaddingHorizontal, FileListPaddingBottom);

        /// <summary>
        /// The panel's width beside a thread column that is <paramref name="mainWidth"/> wide with it (section 10.5):
        /// the frame's 420 wherever the thread keeps its minimum, narrowing to 300 at the minimum window.
        /// </summary>
        public static double WidthFor(double mainWidth) => Math.Clamp(mainWidth - ThreadMinimumWidth, MinimumWidth, Width);

        /// <summary>The file list's height for <paramref name="rows"/> rows in view.</summary>
        public static double FileListHeight(int rows) => rows * FileRowSlot;
    }

    /// <summary>Settings: providers (docs/design/Providers.dc.html).</summary>
    public static class Providers
    {
        public const double HeaderPaddingTop = 18;
        public const double HeaderPaddingHorizontal = 24;
        public const double HeaderPaddingBottom = 14;
        public const double HeaderGap = 4;
        public const double ContentPadding = 24;
        public const double ContentGap = 16;
        public const double ContentMaxWidth = 760;
        public const double CardRadius = 10;
        public const double CardBorder = 1;
        public const double CardHeaderPaddingVertical = 14;
        public const double RowPaddingVertical = 12;
        public const double RowPaddingHorizontal = 16;
        public const double CardHeaderGap = 10;
        public const double RowGap = 12;
        public const double CredentialTextGap = 2;
        public const double BadgePaddingVertical = 3;
        public const double BadgePaddingHorizontal = 7;
        public const double StatusGap = 6;
        public const double StatusTickSize = 11;
        public const double ModelChipGap = 6;
        public const double ModelChipPaddingVertical = 3;
        public const double ModelChipPaddingHorizontal = 10;
        public const double ModelChipBorder = 1;
        public const double FieldWidth = 355;
        public const double FieldHeight = 34;
        public const double FieldPaddingVertical = 8;
        public const double FieldPaddingHorizontal = 10;
        public const double FieldRadius = 8;
        public const double FieldBorder = 1;
        public const double EntryErrorGap = 4;

        /// <summary>PLACEHOLDER (DQ-29): the program's row: its lines 2 apart, as the credential row's.</summary>
        public const double RuntimeLineGap = 2;

        /// <summary>PLACEHOLDER (DQ-29): the not-ready sentence sits this far below the paths and above its buttons.</summary>
        public const double RuntimeProblemGap = 6;

        public static readonly Thickness RuntimeProblemMargin = new(0, RuntimeProblemGap - RuntimeLineGap);

        public static readonly Thickness HeaderPadding = new(HeaderPaddingHorizontal, HeaderPaddingTop, HeaderPaddingHorizontal, HeaderPaddingBottom);
        public static readonly Thickness CardHeaderPadding = new(RowPaddingHorizontal, CardHeaderPaddingVertical);
        public static readonly Thickness RowPadding = new(RowPaddingHorizontal, RowPaddingVertical);
        public static readonly Thickness BadgePadding = new(BadgePaddingHorizontal, BadgePaddingVertical);
        public static readonly Thickness ModelChipPadding = new(ModelChipPaddingHorizontal, ModelChipPaddingVertical);
        public static readonly Thickness DetailBelowMargin = new(RowPaddingHorizontal, 0, RowPaddingHorizontal, RowPaddingVertical);
    }

    /// <summary>Text-only buttons (Pause, Replace token, Disconnect): 13px medium, 1px border, radius 8, padding 6 by 12.</summary>
    public static class TextButton
    {
        public const double PaddingVertical = 6;
        public const double PaddingHorizontal = 12;
        public const double Radius = 8;
        public const double Border = 1;
        public const double FontSize = 13;
        public const double Gap = 8;
    }

    /// <summary>PLACEHOLDER (DQ-9): the minimum window size is not decided.</summary>
    public static class MinimumWindow
    {
        public const double Width = 960;
        public const double Height = 640;
    }

    /// <summary>The status marks (docs/design/WsStates.dc.html).</summary>
    public static class Marks
    {
        public const double Dot = 8;
        public const double RingStroke = 1.5;
        public const double BarWidth = 8;
        public const double BarHeight = 2;
        public const double Diamond = 7;
        public const double DiamondRadius = 1;
        public const double Glyph = 12;
        public const double GlyphStroke = 3;
    }

    /// <summary>
    /// A dialog drawn inside the window over the scrim (docs/design/Dialogs.dc.html): 440 wide (520 where three answers
    /// sit on one row, DQ-50), radius 12, a 1px border, padding 18 by 20, 10 between its parts and 6 more above the
    /// buttons, which are 8 apart; the shadow is 0 12px 32px pop-shadow.
    /// </summary>
    public static class Dialog
    {
        public const double Width = 440;
        public const double WideWidth = 520;
        public const double Radius = 12;
        public const double Border = 1;
        public const double PaddingVertical = 18;
        public const double PaddingHorizontal = 20;
        public const double Gap = 10;
        public const double ButtonsTopMargin = 6;
        public const double ButtonGap = 8;
        public const double ShadowOffsetY = 12;
        public const double ShadowBlur = 32;

        /// <summary>A warning row: the 14px warn triangle at stroke 2.2, 2 down, 8 before the words.</summary>
        public const double WarningGap = 8;
        public const double WarningIconSize = 14;
        public const double WarningIconStroke = 2.2;
        public const double WarningIconTop = 2;

        /// <summary>A literal in a warning, such as a branch: Geist Mono 12 in a 13px line.</summary>
        public const double MonoSize = 12;

        /// <summary>PLACEHOLDER: no frame draws the dialog in a window narrower than it; it keeps this much room each side.</summary>
        public const double WindowMargin = 16;

        public static readonly Thickness Padding = new(PaddingHorizontal, PaddingVertical);
        public static readonly Thickness ButtonsMargin = new(0, ButtonsTopMargin, 0, 0);
        public static readonly Thickness WarningIconMargin = new(0, WarningIconTop, 0, 0);
    }

    /// <summary>
    /// A small menu drawn inside the window (docs/design/Dialogs.dc.html, the ⋯ menu): 240 wide, panel-bg, a 1px border,
    /// radius 10, 4 padding, rows 1 apart with radius 7 and padding 7 by 9, a 13 column for a check, a 13 icon, the words
    /// and a key cap, 8 apart. PLACEHOLDER: where it opens, 4 under the header and right-aligned with its button, is not drawn.
    /// </summary>
    public static class PopupMenu
    {
        public const double Width = 240;
        public const double Radius = 10;
        public const double Border = 1;
        public const double PaddingAll = 4;
        public const double RowGap = 1;
        public const double RowRadius = 7;
        public const double RowPaddingVertical = 7;
        public const double RowPaddingHorizontal = 9;
        public const double RowItemGap = 8;
        public const double CheckColumn = 13;
        public const double IconSize = 13;
        public const double IconStroke = 2;
        public const double AnchorGap = 4;

        public static readonly Thickness Padding = new(PaddingAll);
        public static readonly Thickness RowPadding = new(RowPaddingHorizontal, RowPaddingVertical);

        /// <summary>The ⋯ menu just under the thread header, right-aligned with its ⋯ button.</summary>
        public static readonly Thickness ThreadMenuMargin = new(0, AnchorGap, ThreadHeader.PaddingHorizontal, 0);
    }
}
