using System.Globalization;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// The Changes panel's fixtures (feature 0005, section 9.3): the Main frame's panel, and the states no frame draws
/// (section 10.2). Each is the Main frame's worktree thread with a list set on <see cref="FakeWorld.Changes"/>, but the
/// Scratchpad one. Step 0 of slice 2d wrote them as stubs for the UI stream to build against and to change.
/// </summary>
public static partial class Fixtures
{
    public const string ThreadWithChanges = "thread-with-changes";

    /// <summary>The same thread, its ⋯ menu drawn open for the geometry check (ThreadHeader and Details draw it at 240).</summary>
    public const string ThreadMoreMenu = "thread-more-menu";
    public const string ChangesScratchpad = "changes-scratchpad";
    public const string ChangesNothingYet = "changes-nothing-yet";
    public const string ChangesNoChanges = "changes-no-changes";
    public const string ChangesNotRecorded = "changes-not-recorded";
    public const string ChangesBinary = "changes-binary";
    public const string ChangesCut = "changes-cut";
    public const string ChangesNotes = "changes-notes";
    public const string Changes20000Lines = "changes-20000-lines";

    /// <summary>DQ-67: Saffron cannot run git; the sentence carries Open Providers.</summary>
    public const string ChangesGitMissing = "changes-git-missing";

    /// <summary>The ChangesPanel frame's panel (DELTA-2026-12-07): an R row, a later hunk, hidden characters, a long line, the notes.</summary>
    public const string ChangesPanelFrame = "changes-panel";

    /// <summary>The changes in the whole window with a request waiting (frame ChangesWindow; feature 0050, AC-6 and AC-6a).</summary>
    public const string ChangesWindow = "changes-window";

    /// <summary>The same, and the request goes, as one that something else answered, once the keyboard is on Show it.</summary>
    public const string ChangesRequestGoes = "changes-request-goes";

    /// <summary>The line bound of section 8.3: what the cut fixture shows and the long one holds.</summary>
    public const int MostDiffLines = 20000;

    /// <summary>The file bound of section 8.3: what the long fixture lists in Whole thread.</summary>
    public const int MostFilesListed = 2000;

    /// <summary>The long fixture's one line far wider than the panel (V2d-16), and where it is among the file's lines.</summary>
    public const int LongLineCharacters = 5000;
    public const int LongLineIndex = 3;

    /// <summary>The cut fixture's "4,512 more lines not shown." and "and 312 more files" (section 10.2).</summary>
    public const int CutOmittedLines = 4512;
    public const int CutMoreFiles = 312;

    /// <summary>The Main frame's selected file (<c>Main.dc.html:198</c>); every fixture's first file has this id.</summary>
    public const string SessionFileId = "fixture-from:fixture-to:0";

    private const string SessionPath = "src/core/session.ts";
    private const string ProviderPath = "src/providers/provider.ts";
    private const string CancelTestPath = "test/providers/contract.cancel.test.ts";
    private const string RegularMode = "100644";
    private const string ExecutableMode = "100755";
    private const string LinkMode = "120000";
    private const string NestedMode = "160000";
    private const int Kibibyte = 1024;

    /// <summary><c>Main.dc.html:203-217</c>: the hunk's header, which the panel draws as <c>@@ src/core/session.ts</c>, and the frame's fourteen lines.</summary>
    public static IReadOnlyList<DiffLine> SessionLines { get; } =
    [
        new DiffLine(DiffLineKind.Hunk, "@@ -1,8 +1,12 @@"),
        new DiffLine(DiffLineKind.Context, "import { Session } from './types'", 1, 1),
        new DiffLine(DiffLineKind.Removed, "import { MODELS } from './anthropic-models'", OldNumber: 2),
        new DiffLine(DiffLineKind.Added, "import type { Provider } from '../providers/provider'", NewNumber: 2),
        new DiffLine(DiffLineKind.Context, string.Empty, 3, 3),
        new DiffLine(DiffLineKind.Context, "export async function start(", 4, 4),
        new DiffLine(DiffLineKind.Context, "  session: Session,", 5, 5),
        new DiffLine(DiffLineKind.Added, "  provider: Provider,", NewNumber: 6),
        new DiffLine(DiffLineKind.Context, ") {", 6, 7),
        new DiffLine(DiffLineKind.Removed, "  const model = MODELS[session.model]", OldNumber: 7),
        new DiffLine(DiffLineKind.Added, "  const models = await provider.models()", NewNumber: 8),
        new DiffLine(DiffLineKind.Added, "  const model = models.find(", NewNumber: 9),
        new DiffLine(DiffLineKind.Added, "    (m) => m.id === session.model,", NewNumber: 10),
        new DiffLine(DiffLineKind.Added, "  )", NewNumber: 11),
        new DiffLine(DiffLineKind.Context, "  if (!model) throw new UnknownModel()", 8, 12),
    ];

    private static string FileId(int ordinal) => string.Create(CultureInfo.InvariantCulture, $"fixture-from:fixture-to:{ordinal}");

    private static FileDiffHeader TextHeader(int ordinal, string path, ChangeKind change, long? oldBytes, long? newBytes) => new(
        FileId(ordinal), path, change, FileDiffKind.Text, oldBytes, newBytes, IsLink: false,
        change == ChangeKind.Added ? null : RegularMode, change == ChangeKind.Deleted ? null : RegularMode);

    // docs/design/Main.dc.html lines 189 to 218: three files, the first selected, This round. Whole thread lists one more.
    private static FakeWorld WithChanges(TimeProvider? time)
    {
        FakeWorld world = InWorktree(time);
        ChangedFile[] round =
        [
            new(FileId(0), ChangeKind.Modified, SessionPath),
            new(FileId(1), ChangeKind.Modified, ProviderPath),
            new(FileId(2), ChangeKind.Added, CancelTestPath),
        ];
        world.Changes.Set(MainThread, FakeChangesService.Listing(ChangesScope.ThisRound, round) with { ThreadIsWorking = true, Round = 1 });
        world.Changes.Set(MainThread, FakeChangesService.Listing(ChangesScope.WholeThread, [.. round, new ChangedFile(FileId(3), ChangeKind.Deleted, "src/core/anthropic-models.ts")]) with { ThreadIsWorking = true, Round = 1 });
        world.Changes.SetFile(TextHeader(0, SessionPath, ChangeKind.Modified, 412, 518), SessionLines);
        world.Changes.SetFile(TextHeader(1, ProviderPath, ChangeKind.Modified, 96, 141),
        [
            new DiffLine(DiffLineKind.Hunk, "@@ -1,3 +1,4 @@"),
            new DiffLine(DiffLineKind.Context, "export interface Provider {", 1, 1),
            new DiffLine(DiffLineKind.Context, "  stream(request: TurnRequest): AsyncIterable<ProviderEvent>", 2, 2),
            new DiffLine(DiffLineKind.Added, "  models(): Promise<ModelInfo[]>", NewNumber: 3),
            new DiffLine(DiffLineKind.Context, "}", 3, 4),
        ]);
        world.Changes.SetFile(TextHeader(2, CancelTestPath, ChangeKind.Added, null, 118),
        [
            new DiffLine(DiffLineKind.Hunk, "@@ -0,0 +1,3 @@"),
            new DiffLine(DiffLineKind.Added, "test('a cancelled stream stops part-way', async () => {", NewNumber: 1),
            new DiffLine(DiffLineKind.Added, "  await expectCancelled(provider)", NewNumber: 2),
            new DiffLine(DiffLineKind.Added, "})", NewNumber: 3),
        ]);
        world.Changes.SetFile(TextHeader(3, "src/core/anthropic-models.ts", ChangeKind.Deleted, 64, null),
        [
            new DiffLine(DiffLineKind.Hunk, "@@ -1,2 +0,0 @@"),
            new DiffLine(DiffLineKind.Removed, "export const MODELS = {", OldNumber: 1),
            new DiffLine(DiffLineKind.Removed, "}", OldNumber: 2),
        ]);
        return world;
    }

    // ChangesWindow: the whole thread's four files, a commit offered, and a command that waits.
    private static FakeWorld WholeWindow(TimeProvider? time)
    {
        FakeWorld world = WithChanges(time);
        SetWindowFiles(world);
        world.Commits.Set(DoneState(DoneFiles, WsDoneReview(time)));
        world.Threads.Publish(MainThread, new ApprovalChanged(new ApprovalCard(
            RequestSeq: 900, CallSeq: 899, "run", ToolKind.Command, "npm install --save-dev msw", "It adds a dev dependency so the contract tests can fake a provider that stalls.",
            EveryCommandAsks, ApprovalOfferKind.Exact, OfferLabel: null, MoreWaiting: 0)));
        world.Threads.Publish(MainThread, new HeaderChanged(MainHeader(ThreadState.NeedsYou) with
        {
            Reason = ThreadStateReason.Approval,
            Location = new ThreadLocation(ThreadLocationKind.Project, ProjectSaffron, WorkspaceKind.Worktree, WorktreeBranch, MainBase, SaffronPath),
        }));
        return world;
    }

    // The four files under each other as the frame has them, letter for letter (feature 0050, AC-13).
    private static void SetWindowFiles(FakeWorld world)
    {
        const string modelsPath = "src/providers/anthropic-models.ts";
        ChangedFile[] files =
        [
            new(FileId(0), ChangeKind.Modified, SessionPath),
            new(FileId(1), ChangeKind.Modified, ProviderPath),
            new(FileId(2), ChangeKind.Added, CancelTestPath),
            new(FileId(3), ChangeKind.Deleted, modelsPath),
        ];
        foreach (ChangesScope scope in Enum.GetValues<ChangesScope>())
        {
            world.Changes.Set(MainThread, FakeChangesService.Listing(scope, files) with { ThreadIsWorking = true, Round = 1 });
        }

        world.Changes.SetFile(TextHeader(0, SessionPath, ChangeKind.Modified, 412, 518),
        [
            new DiffLine(DiffLineKind.Hunk, "@@ -1,2 +1,2 @@", 1, 1),
            new DiffLine(DiffLineKind.Context, "import { Session } from './types'", 1, 1),
            new DiffLine(DiffLineKind.Removed, "import { MODELS } from './anthropic-models'", OldNumber: 2),
            new DiffLine(DiffLineKind.Added, "import type { Provider } from '../providers/provider'", NewNumber: 2),
            new DiffLine(DiffLineKind.Hunk, "@@ -210,5 +214,9 @@", 210, 214),
            new DiffLine(DiffLineKind.Context, "export async function start(", 210, 214),
            new DiffLine(DiffLineKind.Context, "  session: Session,", 211, 215),
            new DiffLine(DiffLineKind.Added, "  provider: Provider,", NewNumber: 216),
            new DiffLine(DiffLineKind.Context, ") {", 212, 217),
            new DiffLine(DiffLineKind.Removed, "  const model = MODELS[session.model] ?? fallbackModelFor(session.provider, session.region, options)", OldNumber: 213),
            new DiffLine(DiffLineKind.Added, "  const models = await provider.models()", NewNumber: 218),
            new DiffLine(DiffLineKind.Added, "  const model = models.find(", NewNumber: 219),
            new DiffLine(DiffLineKind.Added, "    (m) => m.id === session.model,", NewNumber: 220),
            new DiffLine(DiffLineKind.Added, "  )", NewNumber: 221),
            new DiffLine(DiffLineKind.Context, "  if (!model) throw new UnknownModel()", 214, 222),
        ]);
        world.Changes.SetFile(TextHeader(1, ProviderPath, ChangeKind.Modified, 96, 141),
        [
            new DiffLine(DiffLineKind.Hunk, "@@ -1,3 +1,5 @@", 1, 1),
            new DiffLine(DiffLineKind.Context, "export interface Provider {", 1, 1),
            new DiffLine(DiffLineKind.Context, "  readonly id: string", 2, 2),
            new DiffLine(DiffLineKind.Added, "  models(): Promise<Model[]>", NewNumber: 3),
            new DiffLine(DiffLineKind.Added, "  stream(request: Request, signal: AbortSignal): AsyncIterable<Part>", NewNumber: 4),
            new DiffLine(DiffLineKind.Context, "}", 3, 5),
        ]);
        string[] test =
        [
            "import { contract } from './contract'", string.Empty, "contract('cancel ends the stream', async (provider) => {", "  const stop = new AbortController()",
            "  const parts = provider.stream(request, stop.signal)", "  await parts.next()", "  stop.abort()", "})",
        ];
        world.Changes.SetFile(TextHeader(2, CancelTestPath, ChangeKind.Added, null, 260),
            [new DiffLine(DiffLineKind.Hunk, "@@ -0,0 +1,8 @@", 0, 1), .. test.Select(static (line, index) => new DiffLine(DiffLineKind.Added, line, NewNumber: index + 1))]);
        world.Changes.SetFile(TextHeader(3, modelsPath, ChangeKind.Deleted, 2048, null),
            [new DiffLine(DiffLineKind.Hunk, "@@ -1,88 +0,0 @@", 1, 0), .. Enumerable.Range(1, 88).Select(static number => new DiffLine(DiffLineKind.Removed, string.Create(CultureInfo.InvariantCulture, $"  model{number}: {{}},"), OldNumber: number))]);
    }

    // No frame (DQ-67): a Scratchpad thread has no repository.
    private static FakeWorld ScratchpadChanges(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        world.Workspace.Publish(new SelectionChanged(new ThreadSelected(OutlineThread)));
        foreach (ChangesScope scope in Enum.GetValues<ChangesScope>())
        {
            world.Changes.Set(OutlineThread, FakeChangesService.Empty(scope, ChangesEmpty.Scratchpad));
        }

        return world;
    }

    // No frame (DQ-67): the first snapshot is still being taken.
    private static FakeWorld NothingRecordedYet(TimeProvider? time) =>
        EmptyChanges(time, ChangesEmpty.NothingRecorded, RecordingState.Recording, threadIsWorking: true);

    // DQ-67: Saffron cannot run git.
    private static FakeWorld GitMissing(TimeProvider? time) =>
        EmptyChanges(time, ChangesEmpty.GitUnavailable, RecordingState.Idle, threadIsWorking: false);

    // No frame (DQ-67): the round changed nothing.
    private static FakeWorld NoChanges(TimeProvider? time) =>
        EmptyChanges(time, ChangesEmpty.NoChanges, RecordingState.Idle, threadIsWorking: false);

    private static FakeWorld EmptyChanges(TimeProvider? time, ChangesEmpty why, RecordingState recording, bool threadIsWorking)
    {
        FakeWorld world = InWorktree(time);
        foreach (ChangesScope scope in Enum.GetValues<ChangesScope>())
        {
            world.Changes.Set(MainThread, FakeChangesService.Empty(scope, why, recording, threadIsWorking));
        }

        return world;
    }

    // No frame (O-11, DQ-72): the last snapshot failed; the last round that was recorded is still listed.
    private static FakeWorld NotRecorded(TimeProvider? time)
    {
        FakeWorld world = WithChanges(time);
        world.Changes.SetRecording(MainThread, RecordingState.Failed, threadIsWorking: false);
        world.Threads.Publish(MainThread, new ChangesRecordingChanged(NotRecorded: true));
        return world;
    }

    // No frame (DQ-68): every file that is listed and not rendered, and a deleted one.
    private static FakeWorld NotRendered(TimeProvider? time)
    {
        FakeWorld world = InWorktree(time);
        (ChangedFile File, FileDiffHeader Header, DiffLine[] Lines)[] files =
        [
            Unrendered(0, "assets/logo.png", ChangeKind.Modified, FileDiffKind.Binary, 44 * Kibibyte, 48 * Kibibyte),
            Unrendered(1, "data/embeddings.json", ChangeKind.Added, FileDiffKind.TooLarge, null, 3355443),
            Unrendered(2, "scripts/build.sh", ChangeKind.Modified, FileDiffKind.ModeOnly, 210, 210, oldMode: RegularMode, newMode: ExecutableMode),
            Unrendered(3, "config/current", ChangeKind.Modified, FileDiffKind.Link, 8, 21, oldMode: LinkMode, newMode: LinkMode),
            Unrendered(4, "vendor/parser", ChangeKind.Added, FileDiffKind.NestedRepository, null, null, newMode: NestedMode),
            Unrendered(5, "src/empty.ts", ChangeKind.Added, FileDiffKind.Empty, null, 0),
            Unrendered(6, "src/core/anthropic-models.ts", ChangeKind.Deleted, FileDiffKind.Text, 64, null, oldMode: RegularMode, newMode: null,
                new DiffLine(DiffLineKind.Hunk, "@@ -1,2 +0,0 @@"), new DiffLine(DiffLineKind.Removed, "export const MODELS = {", OldNumber: 1), new DiffLine(DiffLineKind.Removed, "}", OldNumber: 2)),
        ];
        foreach (ChangesScope scope in Enum.GetValues<ChangesScope>())
        {
            world.Changes.Set(MainThread, FakeChangesService.Listing(scope, [.. files.Select(file => file.File)]));
        }

        foreach ((_, FileDiffHeader header, DiffLine[] lines) in files)
        {
            world.Changes.SetFile(header, lines);
        }

        return world;
    }

    private static (ChangedFile File, FileDiffHeader Header, DiffLine[] Lines) Unrendered(
        int ordinal, string path, ChangeKind change, FileDiffKind kind, long? oldBytes, long? newBytes, string? oldMode = null, string? newMode = RegularMode, params DiffLine[] lines) => (
        new ChangedFile(FileId(ordinal), change, path),
        new FileDiffHeader(
            FileId(ordinal), path, change, kind, oldBytes, newBytes, IsLink: oldMode == LinkMode || newMode == LinkMode,
            oldMode ?? (change == ChangeKind.Added ? null : RegularMode), newMode, kind == FileDiffKind.Link ? LinkTarget : null),
        lines);

    private const string LinkTarget = "../shared/config.json";

    // docs/design/ChangesPanel.dc.html: a working thread's round 1 with a rename, the cut list's count, a later hunk,
    // two hidden characters and a line wider than the panel, and the notes in the frame's order.
    private static FakeWorld PanelFrame(TimeProvider? time)
    {
        FakeWorld world = InWorktree(time);
        ChangedFile[] files =
        [
            new(FileId(0), ChangeKind.Modified, SessionPath),
            new(FileId(1), ChangeKind.Renamed, "src/providers/provider-registry.ts", "src/providers/registry.ts"),
            new(FileId(2), ChangeKind.Added, CancelTestPath),
            new(FileId(3), ChangeKind.Deleted, "src/core/anthropic-models.ts"),
        ];
        ChangesNotes notes = new(new DateTimeOffset(2026, 11, 30, 14, 2, 0, TimeSpan.Zero), OutsideChanges: true, Gap: false, SkippedLarge: 2, SkippedNested: 1, SkippedOther: 0);
        foreach (ChangesScope scope in Enum.GetValues<ChangesScope>())
        {
            world.Changes.Set(MainThread, FakeChangesService.Listing(scope, files) with { MoreFiles = CutMoreFiles, Notes = notes, ThreadIsWorking = true, Round = 1 });
        }

        world.Changes.SetFile(TextHeader(0, SessionPath, ChangeKind.Modified, 412, 9_480),
        [
            new DiffLine(DiffLineKind.Hunk, "@@ -1,3 +1,3 @@"),
            new DiffLine(DiffLineKind.Context, "import { Session } from './types'", 1, 1),
            new DiffLine(DiffLineKind.Removed, "import { MODELS } from './anthropic-models'", OldNumber: 2),
            new DiffLine(DiffLineKind.Added, "import type { Provider } from '../providers/provider'", NewNumber: 2),
            new DiffLine(DiffLineKind.Hunk, "@@ -210,4 +214,6 @@", 210, 214),
            new DiffLine(DiffLineKind.Context, "export async function start(", 210, 214),
            new DiffLine(DiffLineKind.Added, "  const access = \"user\uFFFD // check admin\uFFFD\"", NewNumber: 215, Hidden: [new HiddenCharacter(22, 0x202E), new HiddenCharacter(38, 0x2066)]),
            new DiffLine(DiffLineKind.Added, "  const models = await provider.models({ include: ['claude', 'bedrock', 'vertex'], refresh: true, timeoutMilliseconds: 5000 })", NewNumber: 216),
            new DiffLine(DiffLineKind.Context, "  if (!model) throw new UnknownModel()", 211, 217),
        ]);
        world.Changes.SetFile(new FileDiffHeader(FileId(1), files[1].Path, ChangeKind.Renamed, FileDiffKind.RenamedOnly, 96, 96, IsLink: false, RegularMode, RegularMode), []);
        return world;
    }

    // No frame (DQ-68): a file cut at the line bound with a count, and a list cut at the file bound with a count.
    private static FakeWorld Cut(TimeProvider? time)
    {
        FakeWorld world = InWorktree(time);
        const string path = "data/fixtures.generated.ts";
        foreach (ChangesScope scope in Enum.GetValues<ChangesScope>())
        {
            world.Changes.Set(MainThread, FakeChangesService.Listing(scope, new ChangedFile(FileId(0), ChangeKind.Modified, path)) with { MoreFiles = CutMoreFiles });
        }

        world.Changes.SetFile(
            TextHeader(0, path, ChangeKind.Modified, 612_000, 640_000), GeneratedLines(MostDiffLines),
            new FileDiffCompleted(MostDiffLines, CutOmittedLines, OmittedAtLeast: false, LineEndingsOnly: false));
        return world;
    }

    // No frame (DQ-73): every line the panel can carry under the file list, at once, in a My checkout thread that is working.
    private static FakeWorld WithEveryNote(TimeProvider? time)
    {
        FakeWorld world = WithChanges(time);
        ChangesNotes notes = new(new DateTimeOffset(2026, 11, 30, 14, 2, 0, TimeSpan.Zero), OutsideChanges: true, Gap: true, SkippedLarge: 2, SkippedNested: 1, SkippedOther: 1);
        ChangedFile[] files = [new(FileId(0), ChangeKind.Modified, SessionPath), new(FileId(1), ChangeKind.Modified, ProviderPath), new(FileId(2), ChangeKind.Added, CancelTestPath)];
        foreach (ChangesScope scope in Enum.GetValues<ChangesScope>())
        {
            world.Changes.Set(MainThread, FakeChangesService.Listing(scope, files) with { Notes = notes, Recording = RecordingState.Recording, ThreadIsWorking = true, SharedFolder = true, Round = 1 });
        }

        return world;
    }

    // The performance fixture (AC-6, V2d-16): one file of exactly the line bound, not cut, with one line far wider than
    // the panel. Whole thread lists the file bound: that file, then generated ones, each a few lines.
    private static FakeWorld LongDiff(TimeProvider? time)
    {
        FakeWorld world = InWorktree(time);
        const string path = "data/fixtures.generated.ts";
        ChangedFile first = new(FileId(0), ChangeKind.Modified, path);
        List<ChangedFile> whole = [first];
        for (int ordinal = 1; ordinal < MostFilesListed; ordinal++)
        {
            ChangeKind kind = (ordinal % 5) switch { 0 => ChangeKind.Added, 3 => ChangeKind.Deleted, _ => ChangeKind.Modified };
            string generated = string.Create(CultureInfo.InvariantCulture, $"src/generated/module-{ordinal / 40:D2}/part-{ordinal:D4}.ts");
            whole.Add(new ChangedFile(FileId(ordinal), kind, generated));
            world.Changes.SetFile(TextHeader(ordinal, generated, kind, kind == ChangeKind.Added ? null : 96, kind == ChangeKind.Deleted ? null : 104),
            [
                new DiffLine(DiffLineKind.Hunk, "@@ -1 +1 @@"),
                kind == ChangeKind.Added ? new DiffLine(DiffLineKind.Added, generated, NewNumber: 1) : new DiffLine(DiffLineKind.Removed, generated, OldNumber: 1),
            ]);
        }

        world.Changes.Set(MainThread, FakeChangesService.Listing(ChangesScope.ThisRound, first));
        world.Changes.Set(MainThread, FakeChangesService.Listing(ChangesScope.WholeThread, [.. whole]));
        List<DiffLine> lines = GeneratedLines(MostDiffLines);
        lines[LongLineIndex] = lines[LongLineIndex] with { Text = string.Concat(Enumerable.Repeat("0123456789", LongLineCharacters / 10)) };
        world.Changes.SetFile(TextHeader(0, path, ChangeKind.Modified, 612_000, 640_000), lines);
        return world;
    }

    /// <summary>A hunk header, then lines in a fixed pattern: three of context, one removed, two added.</summary>
    private static List<DiffLine> GeneratedLines(int count)
    {
        const int pattern = 6;
        List<DiffLine> lines = [new DiffLine(DiffLineKind.Hunk, "@@ -1,13333 +1,16666 @@")];
        int oldNumber = 0;
        int newNumber = 0;
        for (int index = 0; lines.Count < count; index++)
        {
            string text = string.Create(CultureInfo.InvariantCulture, $"  {{ id: {index}, name: 'fixture-{index}', enabled: {(index % 2 == 0 ? "true" : "false")} }},");
            lines.Add((index % pattern) switch
            {
                3 => new DiffLine(DiffLineKind.Removed, text, OldNumber: ++oldNumber),
                4 or 5 => new DiffLine(DiffLineKind.Added, text, NewNumber: ++newNumber),
                _ => new DiffLine(DiffLineKind.Context, text, ++oldNumber, ++newNumber),
            });
        }

        return lines;
    }
}
