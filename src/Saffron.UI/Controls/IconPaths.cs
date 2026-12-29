namespace Saffron.UI.Controls;

/// <summary>
/// Path data copied from the frames (docs/design/Main.dc.html). One string per icon; '|' separates the
/// frame's <c>&lt;path&gt;</c> elements. All use a 24-unit view box except the window button glyphs (10).
/// </summary>
public static class IconPaths
{
    public const string SidePanelToggle = "M3 4h18v16H3z|M9 4v16";
    /// <summary>
    /// The app mark, the saffron crocus (top-bar delta, section 8), on its 64-unit grid: one petal, drawn
    /// three times (turned -30 and +30 degrees about the pivot, then unturned on top), and three threads.
    /// </summary>
    public const string CrocusPetal = "M32 8 C43 22 43 40 32 56 C21 40 21 22 32 8 Z";
    public const string CrocusThreads = "M32 46 L32 27 M32 46 L26 30 M32 46 L38 30";
    public const string Search = "M10 4a6 6 0 1 0 0 12 6 6 0 0 0 0-12|m15 15 6 6";

    public const string NewThread = "M5 12h14|M12 5v14";
    public const string Workspace = "M3 4h18v16H3z|M3 9h18|m7 13 2 2-2 2|M12 17h4";
    public const string Workflows = "M3 4h6v6H3z|M15 14h6v6h-6z|M9 7h5a4 4 0 0 1 4 4v3|M15 17h-5a4 4 0 0 1-4-4v-3";

    /// <summary>A workflow in the agent chip's list and on the chip (WorkflowRows, DQ-124): two joined circles.</summary>
    public const string Workflow = "M6 3.5a2.5 2.5 0 1 0 0 5 2.5 2.5 0 0 0 0-5|M18 15.5a2.5 2.5 0 1 0 0 5 2.5 2.5 0 0 0 0-5|M6 8.5v3a3 3 0 0 0 3 3h6a3 3 0 0 1 3 3";
    public const string AgentsAndSkills = "M5 8h14v11H5z|M12 8V4|M9 13h.01|M15 13h.01|M2 13v2|M22 13v2";
    public const string RunHistory = "M12 21a9 9 0 1 0-9-9|M3 5v7h7|M12 8v4l3 2";
    public const string Settings = "M4 7h10|M18 7h2|M4 17h2|M10 17h10|M16 5v4|M8 15v4";

    /// <summary>docs/design/WsNew.dc.html: the side panel's rows, the chips' chevron, the send arrow, the empty thread's mark.</summary>
    public const string ScratchpadThread = "M5 3h11l3 3v15H5z|M9 11h6|M9 16h4";
    public const string Project = "M3 6h7l2 3h9v10H3z";
    public const string Chevron = "m6 9 6 6 6-6";
    public const string Send = "M12 19V5|m6 11 6-6 6 6";
    public const string EmptyThread = "M3 4h18v16H3z|M12 4v16|M12 12h9";

    /// <summary>docs/design/Main.dc.html: Open folder's plus (line 75), the header chip's branch (line 103), the tick of a current choice (line 81).</summary>
    public const string OpenFolder = "M5 12h14|M12 5v14";

    /// <summary>Agents.dc.html: "New agent" and "New skill" (the plus) and "Import from a folder…" (the arrow up out of a tray).</summary>
    public const string NewDefinition = "M5 12h14|M12 5v14";

    public const string ImportDefinition = "M12 15V4|m7 9 5-5 5 5|M5 20h14";
    public const string Branch = "M6 3v12|M18 9a9 9 0 0 1-9 9|M6 15a3 3 0 1 0 0 6 3 3 0 0 0 0-6|M18 3a3 3 0 1 0 0 6 3 3 0 0 0 0-6";
    public const string Check = "m4 12 5 5L20 6";

    /// <summary>A cross: a finding not brought in (AgentsSheet, DQ-87), a save refused (DQ-88).</summary>
    public const string Cross = "M6 6l12 12|M18 6 6 18";

    /// <summary>A closed row that opens (AgentsSheet, DQ-87); <see cref="Chevron"/> points down when it is open.</summary>
    public const string ChevronRight = "m9 6 6 6-6 6";

    /// <summary>docs/design/ThreadSingle.dc.html: the header's More button (three dots drawn as 1.2 circles at stroke 2.4).</summary>
    public const string More = "M3.8 12a1.2 1.2 0 1 0 2.4 0 1.2 1.2 0 1 0-2.4 0|M10.8 12a1.2 1.2 0 1 0 2.4 0 1.2 1.2 0 1 0-2.4 0|M17.8 12a1.2 1.2 0 1 0 2.4 0 1.2 1.2 0 1 0-2.4 0";

    /// <summary>docs/design/ThreadHeader.dc.html: Changes as the panel icon, once the header has no room for its word (DQ-80).</summary>
    /// <summary>Feature 0050, AC-6: the panel's view fills the window; and goes back (frame ChangesWindow), its reverse.</summary>
    public const string WholeWindow = "M15 3h6v6M9 21H3v-6M21 3l-7 7M3 21l7-7";
    public const string BackFromWhole = "M4 14h6v6M20 10h-6V4M14 10l7-7M3 21l7-7";
    public const string ChangesPanel = "M3 4h18v16H3z|M15 4v16";

    /// <summary>docs/design/Details.dc.html: Events in the ⋯ menu, a list, so the header never draws the page icon twice (DQ-89, DQ-90).</summary>
    public const string List = "M9 6h11|M9 12h11|M9 18h11|M4 6h.01|M4 12h.01|M4 18h.01";

    /// <summary>docs/design/Dialogs.dc.html: Delete thread… in the menu, and the warn triangle of the delete dialog's warning rows.</summary>
    public const string Trash = "M4 7h16|M9 7V4h6v3|M6 7l1 13h10l1-13";

    /// <summary>The warn triangle: the delete dialog's warning rows, and My checkout's second line (Projects.dc.html; DQ-57).</summary>
    public const string Warn = "M12 3 2 20h20z|M12 10v4|M12 17h.01";

    /// <summary>The key in the first-run card's tile (FirstRun.dc.html; DQ-15).</summary>
    public const string Key = "M8 11a4 4 0 1 0 0 8 4 4 0 0 0 0-8|m11 12 9-9|m17 6 3 3";

    /// <summary>Three quarters of a ring in a 14-unit box, stroke 2: the spinner in Start thread (DQ-54).</summary>
    public const string Spinner = "M7 1a6 6 0 1 0 6 6";

    /// <summary>Three quarters of a ring in a 24-unit box: the Git row's Checking spinner (frame Details, DQ-105).</summary>
    public const string CheckingSpinner = "M12 3a9 9 0 1 0 9 9";

    /// <summary>docs/design/WsNew.dc.html: the return icon in the key cap beside Start thread (delta 2026-12-01, item 3).</summary>
    public const string Return = "M20 5v7a3 3 0 0 1-3 3H5|m9 11-4 4 4 4";

    /// <summary>docs/design/ProvidersCard.dc.html: the data line's info icon (a circle r 9 drawn as two arcs, a stem, a dot; DQ-14).</summary>
    public const string Info = "M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18|M12 11v5|M12 8h.01";

    /// <summary>
    /// Delta 2026-12-01: the Retried divider's icon (States, DQ-33), the approval card's rule shield (ThreadCards, DQ-36)
    /// and the Interrupted line's square (ThreadSingle, DQ-17; the frame's rect x 7, y 7, 10 by 10, rx 1, as a path).
    /// </summary>
    public const string Retry = "M4 12a8 8 0 0 1 14-5l2 2|M20 4v5h-5";

    /// <summary>The workflow strip's loop, before its sentence (Main: 13 px at stroke 2).</summary>
    public const string Loop = "M4 12a8 8 0 0 1 14-5l2 2|M20 4v5h-5|M20 12a8 8 0 0 1-14 5l-2-2|M4 20v-5h5";

    /// <summary>Stages in the thread's ⋯ menu (DQ-188): the rail's Workflows mark, as no frame draws the row.</summary>
    public const string Stages = Workflows;
    public const string Shield = "M12 3 4 6v6c0 5 3.5 8 8 9 4.5-1 8-4 8-9V6z";
    public const string StopSquare = "M8 7h8a1 1 0 0 1 1 1v8a1 1 0 0 1-1 1H8a1 1 0 0 1-1-1V8a1 1 0 0 1 1-1z";

    public const string WindowMinimise = "M1 5h8";
    public const string WindowMaximise = "M1.5 1.5h7v7h-7z";
    public const string WindowClose = "m1.5 1.5 7 7|m8.5 1.5-7 7";

    /// <summary>Jump to the end (TerminalDrawer, "Scrolled back").</summary>
    public const string ToEnd = "M12 5v14|m6 13 6 6 6-6";

    /// <summary>Terminal in the ⋯ menu (ThreadHeader, Details).</summary>
    public const string Terminal = "m5 8 4 4-4 4|M12 17h7";

    /// <summary>A command's tab is read only (WsTerminal).</summary>
    public const string Lock = "M6 11h12v9H6z|M9 11V8a3 3 0 0 1 6 0v3";
}
