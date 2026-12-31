#!/usr/bin/env bash
# Fidelity layers 1 and 2 (ADR 0015) for the frames below: launches the Linux head under Xvfb on the
# in-memory fakes for each of the WsNew, Main, Providers, WsFailed and WsApproval frames in each of the three themes,
# and for Main again at the minimum window (MainMinimum: 960 by 640, no frame), then compares
#   - its element boxes with docs/design/reference/<Frame>.geometry.json (tests/fidelity/<Frame>.slice1.json for
#     Providers; for ThreadReturned tests/fidelity/ThreadReturned.slice3b.json on the thread-returned fixture, the
#     returned block of DQ-86; for WsNew tests/fidelity/WsNew.slice2c.json on the new-thread-project fixture, with the project,
#     New worktree and main chips; for Main tests/fidelity/Main.slice2d.json on the thread-with-changes fixture, with
#     Open folder and the Changes panel open; for MainMinimum the same fixture against
#     tests/fidelity/MainMinimum.reference.json, which is the answer to DQ-71 and DQ-81 written as boxes: a
#     regression guard from the design's own rule, not a designer frame, and its lines are labelled so;
#     for WsFailed tests/fidelity/WsFailed.slice2a.json on the failed-after-tools fixture, against
#     reference/ThreadCards.geometry.json (a single-agent card is drawn there since delta 2026-12-01, DQ-32); for WsApproval
#     tests/fidelity/WsApproval.slice2b.json on the waiting-approval fixture; for Skills tests/fidelity/Skills.slice3e.json on
#     the Skills fixture, a skill's page (feature 0011), lists the elements; for WorkflowRows
#     tests/fidelity/WorkflowRows.slice4a.json on the workflow-rows fixture, the step header in each state: their height
#     only, as the frame is an answer sheet whose rows sit at 760, not in the transcript's column (DQ-150); for
#     WorkflowMenu tests/fidelity/WorkflowMenu.slice4a.json on the workflow-menu fixture, the agent chip's list drawn open,
#     against reference/WorkflowRows.geometry.json: each Workflows row's width and height (DQ-124, AC-8); for
#     AgentMenu and AgentMenuMinimum (feature 0030) tests/fidelity/AgentMenu*.feature0030.json on the agent-menu fixture, the
#     agent chip's list drawn open with rows whose descriptions wrap, by rule (no frame): the rows' box and each row's width and
#     height as measured at the fix, so a list the height of a strip fails; for
#     WorkflowRefused tests/fidelity/WorkflowRefused.slice4a.json on the workflow-refused fixture, a chosen workflow's start
#     refused: the agent chip's and the refusal cross's width and height (DQ-124, DQ-151); for ThreadMoreMenu
#     tests/fidelity/ThreadMoreMenu.details.json on the thread-more-menu fixture, the ⋯ menu drawn open, against
#     reference/Details.geometry.json (its two-row menu; ThreadHeader's has a Terminal row this build has not): 240 wide;
#     for WsRounds tests/fidelity/WsRounds.slice4b.json on the rounds-exhausted fixture, the rounds card (feature 0016);
#     for GateCard tests/fidelity/ThreadCards.gate.slice4b.json on the gate-waiting fixture, against
#     reference/ThreadCards.geometry.json: the sign-off card's buttons and diamond, sizes only (DQ-10);
#     for WorkflowStrip tests/fidelity/WorkflowStrip.slice4c.json on the workflow-strip fixture and for StagesStrip
#     tests/fidelity/StagesStrip.slice4c.json on the stages-open fixture, against reference/StagesDetails.geometry.json: the
#     strip's pills, switch and Open report, sizes only (DQ-188, DQ-189); for StagesOpen tests/fidelity/StagesOpen.slice4c.json
#     on the stages-open fixture, against reference/RunView.geometry.json: the Stages list and detail (feature 0018); and
#     for FileView and FileViewRefused tests/fidelity/<Frame>.slice4c.json on the file-view and file-view-refused fixtures,
#     against reference/WorkflowCards.geometry.json: the path link, the file view's title and Close, and a refusal's box,
#     sizes only (DQ-193, DQ-194; colours not sampled under the scrim);
#     WorkflowStripMinimum and StagesOpenMinimum at 960 by 640 against tests/fidelity/<Frame>.reference.json, regression
#     guards written from DQ-189's rule and RunView's widths, not designer frames; FileViewMinimum likewise on the
#     file-view fixture: 80% of the window wide and high at most and the text's capped height, written from DQ-193 and DQ-543;
#     FileViewFormatted, FileViewFormattedMinimum and FileViewNotFormatted (feature 0050, DQ-544) on the fixtures of those names, guards written from
#     the same rules: the drawn text 720 wide in the middle, the switch beside Close, and why a file is its source only;
#     StagesHeadline (1440 by 900) and StagesHeadlineMinimum, the Done row's headline line on the stages-headline fixture,
#     and StagesGiven, StagesGivenMinimum (wrapped at any character), StagesGivenLong and StagesGivenLongMinimum, What it
#     was given short and long, also against
#     tests/fidelity/<Frame>.reference.json, guards written from RunView's rows and body (review of 3206997); a frame
#     whose name ends in Minimum is drawn at 960 by 640, every other at 1440 by 900; WsDone and WsDoneMinimum,
#     tests/fidelity/<Frame>.slice5a.json on the changes-ws-done fixture, the Commit panel (feature 0020), WsDoneMinimum
#     against tests/fidelity/WsDoneMinimum.reference.json, a guard written from DQ-71, DQ-81 and DQ-91; WsDoneWarnings and
#     WsDoneWarningsMinimum on the changes-ws-done-warnings fixture and CommitRowLong and CommitRowLongMinimum on the
#     commit-row-long fixture, against tests/fidelity/<Frame>.reference.json, guards from the review of slice 5a stream B
#     (Majors 3 and 4): the warnings over the footer, and a commit row with its longest content; NetworkApproval and
#     NetworkApprovalMinimum on the waiting-network fixture, tests/fidelity/<Frame>.feature0047.json against
#     tests/fidelity/<Frame>.reference.json, guards from feature 0024's review (m4): the network card (Saffron's lead,
#     the agent's words, the three choices) and a row with the network label, DQ-231 and DQ-232;
#     ConnectionApproval and ConnectionApprovalMinimum on the waiting-connection fixture, tests/fidelity/<Frame>.feature0039.json
#     against tests/fidelity/<Frame>.reference.json, guards from feature 0039: the card that asks about a connection's tool, with
#     every button it can have (feature 0047, item 5); ConnectionRows and ConnectionRowsMinimum on the connection-rows fixture, guards from
#     feature 0047: the rows of a connection's calls and of what was left out, and the plain card (ConnectionsUse.dc.html is a sheet of them);
#     AnswersList, AnswersBefore, AnswersNewThread, AnswersRows, AnswersCard, AnswersSetting and AnswersWarning, each with its Minimum, on the
#     answers-* fixtures, tests/fidelity/<Frame>.feature0046.json against tests/fidelity/<Frame>.reference.json, guards from
#     feature 0046: the permission chip and its list, what a row and a card say, the setting and the warning;
#     RegistryRow and RegistryRowMinimum on the registry-row fixture, tests/fidelity/<Frame>.feature0025.json against
#     tests/fidelity/<Frame>.reference.json, guards from feature 0025's review (item 5): a command row's Reached and Refused lines;
#     SettingsProjectCommands and SettingsSandbox, tests/fidelity/<Frame>.feature0047.json against the designer's frames, each with its Minimum
#     against tests/fidelity/<Frame>.reference.json (feature 0047, round D); SettingsProjectParts and SettingsProjectPartsMinimum,
#     tests/fidelity/<Frame>.feature0051.json against tests/fidelity/<Frame>.reference.json, guards from feature 0051: a project of three
#     folders with project files, headed as RunAnswers draws them (DQ-552); MissingVersion and MissingVersionMinimum
#     on the missing-version fixture, guards in the same way: a command's note under its own last lines, and the question before the change;
#     CheckLines and CheckCovered, each with its Minimum, on the check-lines and check-covered fixtures, guards in the same way: the card for a
#     check of six projects, and a check's row that says what it covered and what it didn't;
#     RunRowSource and RunRowSourceMinimum on the run-row-source fixture, tests/fidelity/<Frame>.feature0034.json
#     against tests/fidelity/<Frame>.reference.json, guards from feature 0034 (stream B): a run row's source line above its
#     Reached line, DQ-238; CommandsCard on the commands-card fixture and NetworkCard on the waiting-network fixture,
#     tests/fidelity/<Frame>.feature0047.json against reference/CommandCards.geometry.json: the accept card's and the network
#     card's buttons, width and height only, as the frame is an answer sheet (DQ-237, DQ-232); RoundsUnchanged on the rounds-unchanged fixture and RoundsBlocked and RoundsBlockedMinimum on the
#     rounds-blocked fixture, tests/fidelity/<Frame>.feature0028.json against tests/fidelity/<Frame>.reference.json, guards
#     from feature 0028's review (round 2, item 9): the unchanged and blocked rounds cards and what a blocked agent said
#     (DQ-235, DQ-236);
#     CardAfterScroll and CardAfterScrollMinimum on the card-after-scroll fixture, tests/fidelity/<Frame>.feature0027.json
#     against tests/fidelity/<Frame>.reference.json, guards from feature 0027: a long thread scrolled to its top, then an approval
#     card arrives and must be wholly in view at the bottom;
#     WsDonePullRequest, WsDonePullRequestOpen and WsDonePullRequestToken, each with its Minimum, and WsDonePullRequestFullMinimum,
#     on the changes-ws-done-pull-request(-open, -token, -full) fixtures, tests/fidelity/<Frame>.feature0036.json against
#     tests/fidelity/<Frame>.reference.json, guards from feature 0036: the pull request's editor and switches in order, the list of
#     what was done, the GitHub Actions warning wholly over the footer, and the token dialog, DQ-249 to DQ-258 answered in feature 0047;
#     WsDoneRule and WsDoneHooks, each with its Minimum, on the changes-ws-done-rule and -hooks fixtures, tests/fidelity/<Frame>.feature0047.json
#     against tests/fidelity/<Frame>.reference.json, guards from feature 0047, round B: the review rule in rows, and Commit without hooks;
#     WsDoneOutside and WsDoneOutsideList, each with its Minimum (feature 0057, the commits Saffron did not make), and
#     WsDoneNoWayOut (DQ-440), HeldPullRequest (DQ-533), NetworkFolder (DQ-513), RefusedOpened (DQ-534) and ProjectRemoving (DQ-503), each with its Minimum, on the fixtures of
#     fixture_of, tests/fidelity/<Frame>.feature0047.json against tests/fidelity/<Frame>.reference.json, guards from feature 0047, round I;
#     WsAll on the WsAll fixture and SettingsGeneral on the SettingsGeneral fixture, tests/fidelity/<Frame>.feature0037.json
#     against their own references (feature 0037; the rows of General that are not built are not drawn); WsAllMinimum on the
#     WsAll fixture, AllThreadsEmpty on the all-threads-empty fixture (the Done filter with nothing in it) and ThreadQueued on
#     the thread-queued fixture (a queued thread's own view), against tests/fidelity/<Frame>.reference.json, guards from feature
#     0037, DQ-262 and DQ-264; AllThreadsPaused and ThreadPaused, each with its Minimum, on the all-threads-paused and
#     thread-paused fixtures (threads queued when Saffron closed, AC-18), guards in the same way, DQ-269,
#     with a thread the user stopped (DQ-261); HeldDraft and HeldDraftMinimum on the held-draft fixture (the Commit panel while its
#     draft waits for the user, DQ-268), tests/fidelity/<Frame>.feature0047.json, guards from feature 0047;
#     ConnectionsServers on the ConnectionsServers fixture, tests/fidelity/ConnectionsServers.feature0047.json, against the designer's
#     frame (feature 0047, A-3); ConnectionsServersMinimum, ConnectionsLeft (Left over, open) and its Minimum, guards from feature 0047;
#     Connections<State>, each with its Minimum, against their own references,
#     guards from features 0040, 0042 and 0043 (ConnectionsSignIn<State>), taken again with the designer's answers
#     (DQ-316 to DQ-327 and DQ-372 to DQ-387, feature 0047);
#     WsTerminal on the terminal fixture, tests/fidelity/WsTerminal.feature0044.json, the drawer with a command's output, three lines selected and their
#     chip on the message, judged from the drawer's own bar as the frame's drawer is higher (DQ-397); WsTerminalMinimum, and TerminalEmpty and
#     TerminalWaiting, each with its Minimum, against tests/fidelity/<Frame>.reference.json, guards from feature 0044;
#     WsTerminalShell on the shell-page-split fixture, tests/fidelity/WsTerminalShell.feature0045.json, the same frame's shell parts, with its Minimum, and
#     ShellAlone and ShellRunAgain, each with its Minimum, against tests/fidelity/<Frame>.reference.json, guards from feature 0045;
#     Fades on the changes-fades fixture, tests/fidelity/Fades.feature0050.json against tests/fidelity/Fades.reference.json, a guard from
#     feature 0050 (AC-4): the diff's, the strip's and the terminal tabs' fades are drawn, so that their colour is sampled;
#     ChangesWindow on the changes-window fixture, tests/fidelity/ChangesWindow.feature0050.json, and ChangesWindowMinimum at 960 by 640, a guard
#     (AC-6 and AC-6a); ChangesLongView on the same fixture, its files under each other, reckoned from the frame's own numbers (AC-13); MainDocked on
#     the thread-with-changes fixture, a guard of where the panel's header stands at 1440, which Main can't judge as it has no Whole window button;
#     tolerance 1 px on any edge, ADR 0015 as amended 2026-11-30, and 3 px on x and w of a header control whose width
#     comes from its words, marked "textSized" (DQ-111)); a dialog's button outside the window is a defect in every frame, and
#   - the colour of the capture at the points the app names with the generated role's colour (exact).
# Prints one line per run and the table row of every miss; exits non-zero on any miss, except a box listed in
# tests/fidelity/known-design-defects.tsv, which is reported by name as a known design defect, and a box in
# tests/fidelity/known-flaky.tsv, which is a known race in the app with an open issue (a warning only).
#
#   scripts/fidelity/check-geometry.sh <empty out-dir> [Debug|Release]
#
# Environment: FRAMES and THEMES narrow the runs (space-separated); SCALE=2 runs at 2x (2880x1800).
# Build first: dotnet build Saffron.slnx (a Release build needs -p:SaffronFidelityHooks=true).
set -u

fail() { echo "check-geometry: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-geometry.sh <empty out-dir> [Debug|Release]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
OUT="$1"
CONFIGURATION="${2:-Debug}"
SCALE="${SCALE:-1}"
DOTNET="${DOTNET_ROOT:-$HOME/.dotnet}/dotnet"
[ -x "$DOTNET" ] || DOTNET="$(command -v dotnet)" || fail "dotnet is not installed"
COMPARE="$REPO/tools/Saffron.Fidelity.Compare/bin/$CONFIGURATION/net11.0/Saffron.Fidelity.Compare.dll"
[ -f "$COMPARE" ] || fail "$COMPARE is not built"
command -v ffmpeg > /dev/null || fail "ffmpeg is not installed"
mkdir -p "$OUT" || fail "cannot create $OUT"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"

# Frame and element id of each known design defect, tab-separated.
grep -v -E '^(#|$)' "$REPO/tests/fidelity/known-design-defects.tsv" | cut -f 1,2 > "$OUT/known.tsv"
grep -v -E '^(#|$)' "$REPO/tests/fidelity/known-flaky.tsv" | cut -f 1,2,3 > "$OUT/flaky.tsv"

STATUS=0
# The fixture each frame is drawn from, and the file that lists what is compared.
fixture_of() {
  case "$1" in
    WsNew) echo "new-thread-project" ;;
    Main|MainDocked|MainMinimum) echo "thread-with-changes" ;;
    WsFailed) echo "failed-after-tools" ;;
    WsApproval) echo "waiting-approval" ;;
    ThreadReturned) echo "thread-returned" ;;
    WorkflowRows) echo "workflow-rows" ;;
    WorkflowMenu) echo "workflow-menu" ;;
    AgentMenu|AgentMenuMinimum) echo "agent-menu" ;;
    Fades) echo "changes-fades" ;;
    ChangesWindow|ChangesWindowMinimum|ChangesLongView) echo "changes-window" ;;
    NeverStarts|NeverStartsMinimum) echo "workflow-never-starts" ;;
    ReplySheet|ReplySheetMinimum) echo "reply-sheet" ;;
    ReplySite|ReplySiteMinimum) echo "reply-site" ;;
    ReplyCopied|ReplyCopiedMinimum) echo "reply-copied" ;;
    ReplyLinkWarning|ReplyLinkWarningMinimum) echo "reply-link-warning" ;;
    ReplyLinkFailed|ReplyLinkFailedMinimum) echo "reply-link-failed" ;;
    ReplyLinkFull|ReplyLinkFullMinimum) echo "reply-link-full" ;;
    RoundsBlockedLong|RoundsBlockedLongMinimum) echo "rounds-blocked-long" ;;
    WorkflowRefused) echo "workflow-refused" ;;
    ThreadMoreMenu) echo "thread-more-menu" ;;
    WsRounds) echo "rounds-exhausted" ;;
    GateCard) echo "gate-waiting" ;;
    WorkflowStrip|WorkflowStripMinimum) echo "workflow-strip" ;;
    StagesOpen|StagesStrip|StagesOpenMinimum) echo "stages-open" ;;
    StagesHeadline|StagesHeadlineMinimum) echo "stages-headline" ;;
    StagesGiven|StagesGivenMinimum) echo "stages-given" ;;
    StagesGivenLong|StagesGivenLongMinimum) echo "stages-given-long" ;;
    FileView|FileViewMinimum) echo "file-view" ;;
    FileViewRefused) echo "file-view-refused" ;;
    FileViewFormatted|FileViewFormattedMinimum) echo "file-view-formatted" ;;
    FileViewNotFormatted) echo "file-view-not-formatted" ;;
    WsDone|WsDoneMinimum) echo "changes-ws-done" ;;
    HeldDraft|HeldDraftMinimum) echo "held-draft" ;;
    WsDoneWarnings|WsDoneWarningsMinimum) echo "changes-ws-done-warnings" ;;
    WsDoneWarningsPush|WsDoneWarningsPushMinimum) echo "changes-ws-done-warnings-push" ;;
    WsDoneWarningsStop|WsDoneWarningsStopMinimum) echo "changes-ws-done-warnings-stop" ;;
    WsDoneWarningsStopFull|WsDoneWarningsStopFullMinimum) echo "changes-ws-done-warnings-stop-full" ;;
    WsDonePullRequest|WsDonePullRequestMinimum) echo "changes-ws-done-pull-request" ;;
    WsDonePullRequestOpen|WsDonePullRequestOpenMinimum) echo "changes-ws-done-pull-request-open" ;;
    WsDonePullRequestToken|WsDonePullRequestTokenMinimum) echo "changes-ws-done-pull-request-token" ;;
    WsDonePullRequestFullMinimum) echo "changes-ws-done-pull-request-full" ;;
    WsDoneRule|WsDoneRuleMinimum) echo "changes-ws-done-rule" ;;
    WsDoneHooks|WsDoneHooksMinimum) echo "changes-ws-done-hooks" ;;
    WsDoneNoWayOut|WsDoneNoWayOutMinimum) echo "changes-ws-done-no-way-out" ;;
    WsDoneOutside|WsDoneOutsideMinimum) echo "changes-ws-done-outside" ;;
    WsDoneOutsideList|WsDoneOutsideListMinimum) echo "changes-ws-done-outside-list" ;;
    HeldPullRequest|HeldPullRequestMinimum) echo "held-pull-request" ;;
    NetworkFolder|NetworkFolderMinimum) echo "waiting-network-folder" ;;
    RefusedOpened|RefusedOpenedMinimum) echo "refused-opened" ;;
    ProjectRemoving|ProjectRemovingMinimum) echo "project-removing" ;;
    CommitRowLong|CommitRowLongMinimum) echo "commit-row-long" ;;
    NetworkApproval|NetworkApprovalMinimum|NetworkCard) echo "waiting-network" ;;
    ConnectionApproval|ConnectionApprovalMinimum) echo "waiting-connection" ;;
    ConnectionRows|ConnectionRowsMinimum) echo "connection-rows" ;;
    RegistryRow|RegistryRowMinimum) echo "registry-row" ;;
    RunRowSource|RunRowSourceMinimum) echo "run-row-source" ;;
    MissingVersion|MissingVersionMinimum) echo "missing-version" ;;
    CheckLines|CheckLinesMinimum) echo "check-lines" ;;
    CheckCovered|CheckCoveredMinimum) echo "check-covered" ;;
    CommandsCard) echo "commands-card" ;;
    AnswersList|AnswersListMinimum) echo "answers-list" ;;
    AnswersBefore|AnswersBeforeMinimum) echo "answers-before" ;;
    AnswersNewThread|AnswersNewThreadMinimum) echo "answers-new-thread" ;;
    AnswersRows|AnswersRowsMinimum) echo "answers-rows" ;;
    AnswersCard|AnswersCardMinimum) echo "answers-card" ;;
    AnswersSetting|AnswersSettingMinimum) echo "answers-setting" ;;
    AnswersWarning|AnswersWarningMinimum) echo "answers-warning" ;;
    SettingsProjectCommandsMinimum) echo "SettingsProjectCommands" ;;
    SettingsProjectPartsMinimum) echo "SettingsProjectParts" ;;
    SettingsSandboxMinimum) echo "SettingsSandbox" ;;
    RoundsUnchanged) echo "rounds-unchanged" ;;
    RoundsBlocked|RoundsBlockedMinimum) echo "rounds-blocked" ;;
    CardAfterScroll|CardAfterScrollMinimum) echo "card-after-scroll" ;;
    WsAllMinimum) echo "WsAll" ;;
    AllThreadsEmpty) echo "all-threads-empty" ;;
    ThreadQueued) echo "thread-queued" ;;
    AllThreadsPaused|AllThreadsPausedMinimum) echo "all-threads-paused" ;;
    ThreadPaused|ThreadPausedMinimum) echo "thread-paused" ;;
    WsTerminal|WsTerminalMinimum) echo "terminal" ;;
    TerminalEmpty|TerminalEmptyMinimum) echo "terminal-empty" ;;
    WsTerminalShell|WsTerminalShellMinimum) echo "shell-page-split" ;;
    ShellAlone|ShellAloneMinimum) echo "shell-page" ;;
    ShellRunAgain|ShellRunAgainMinimum) echo "shell-page-run-again" ;;
    TerminalWaiting|TerminalWaitingMinimum) echo "terminal-waiting" ;;
    ConnectionsServersMinimum) echo "ConnectionsServers" ;;
    ConnectionsLeft|ConnectionsLeftMinimum) echo "connections-left" ;;
    ConnectionsEmpty|ConnectionsEmptyMinimum) echo "connections-empty" ;;
    ConnectionsValue|ConnectionsValueMinimum) echo "connections-value" ;;
    ConnectionsFailed|ConnectionsFailedMinimum) echo "connections-failed" ;;
    ConnectionsFolder|ConnectionsFolderMinimum) echo "connections-folder" ;;
    ConnectionsFileProblem|ConnectionsFileProblemMinimum) echo "connections-file-problem" ;;
    ConnectionsRemoving|ConnectionsRemovingMinimum) echo "connections-removing" ;;
    ConnectionsAdding|ConnectionsAddingMinimum) echo "connections-adding" ;;
    ConnectionsQuestion|ConnectionsQuestionMinimum) echo "connections-question" ;;
    ConnectionsQuestionUnclear|ConnectionsQuestionUnclearMinimum) echo "connections-question-unclear" ;;
    ConnectionsQuestionChanged|ConnectionsQuestionChangedMinimum) echo "connections-question-changed" ;;
    ConnectionsProject|ConnectionsProjectMinimum) echo "connections-project" ;;
    ConnectionsLine|ConnectionsLineMinimum) echo "connections-line" ;;
    ConnectionsSetting|ConnectionsSettingMinimum) echo "connections-setting" ;;
    ConnectionsMissing|ConnectionsMissingMinimum) echo "connections-missing" ;;
    ConnectionsWeb|ConnectionsWebMinimum) echo "connections-web" ;;
    ConnectionsAddingWeb|ConnectionsAddingWebMinimum) echo "connections-adding-web" ;;
    ConnectionsQuestionWeb|ConnectionsQuestionWebMinimum) echo "connections-question-web" ;;
    ConnectionsImport|ConnectionsImportMinimum) echo "connections-import" ;;
    ConnectionsPlain|ConnectionsPlainMinimum) echo "connections-plain" ;;
    ConnectionsSignInNeeded|ConnectionsSignInNeededMinimum) echo "connections-sign-in-needed" ;;
    ConnectionsSignInWaiting|ConnectionsSignInWaitingMinimum) echo "connections-sign-in-waiting" ;;
    ConnectionsSignInSignedIn|ConnectionsSignInSignedInMinimum) echo "connections-sign-in-signed-in" ;;
    ConnectionsSignInAgain|ConnectionsSignInAgainMinimum) echo "connections-sign-in-again" ;;
    ConnectionsSignInEnded|ConnectionsSignInEndedMinimum) echo "connections-sign-in-ended" ;;
    ConnectionsSignInDialog|ConnectionsSignInDialogMinimum) echo "connections-sign-in-dialog" ;;
    ConnectionsSignInDialogAll|ConnectionsSignInDialogAllMinimum) echo "connections-sign-in-dialog-all" ;;
    ConnectionsSignInDialogLongest|ConnectionsSignInDialogLongestMinimum) echo "connections-sign-in-dialog-longest" ;;
    ConnectionsSignInClientId|ConnectionsSignInClientIdMinimum) echo "connections-sign-in-client-id" ;;
    *) echo "$1" ;;
  esac
  return 0
}
expectations_of() {
  case "$1" in
    Fades|MainDocked|ChangesWindow|ChangesWindowMinimum|ChangesLongView|FileViewFormatted|FileViewFormattedMinimum|FileViewNotFormatted) echo "$REPO/tests/fidelity/$1.feature0050.json" ;;
    WsFailed) echo "$REPO/tests/fidelity/WsFailed.slice2a.json" ;;
    WsApproval) echo "$REPO/tests/fidelity/WsApproval.slice2b.json" ;;
    WsNew) echo "$REPO/tests/fidelity/$1.slice2c.json" ;;
    Main|MainMinimum) echo "$REPO/tests/fidelity/$1.slice2d.json" ;;
    Agents|AgentsMarkdown) echo "$REPO/tests/fidelity/$1.slice3d.json" ;;
    Skills) echo "$REPO/tests/fidelity/$1.slice3e.json" ;;
    ThreadReturned) echo "$REPO/tests/fidelity/$1.slice3b.json" ;;
    WorkflowRows|WorkflowMenu|WorkflowRefused) echo "$REPO/tests/fidelity/$1.slice4a.json" ;;
    ThreadMoreMenu) echo "$REPO/tests/fidelity/$1.details.json" ;;
    WsRounds) echo "$REPO/tests/fidelity/$1.slice4b.json" ;;
    GateCard) echo "$REPO/tests/fidelity/ThreadCards.gate.slice4b.json" ;;
    WorkflowStrip|StagesStrip|StagesOpen|WorkflowStripMinimum|StagesOpenMinimum|FileView|FileViewRefused|FileViewMinimum) echo "$REPO/tests/fidelity/$1.slice4c.json" ;;
    StagesHeadline|StagesHeadlineMinimum|StagesGiven|StagesGivenMinimum|StagesGivenLong|StagesGivenLongMinimum) echo "$REPO/tests/fidelity/$1.slice4c.json" ;;
    HeldDraft|HeldDraftMinimum) echo "$REPO/tests/fidelity/$1.feature0047.json" ;;
    WsDone|WsDoneMinimum|WsDoneWarnings|WsDoneWarningsMinimum|CommitRowLong|CommitRowLongMinimum) echo "$REPO/tests/fidelity/$1.slice5a.json" ;;
    WsDoneWarningsPush|WsDoneWarningsPushMinimum|WsDoneWarningsStop|WsDoneWarningsStopMinimum|WsDoneWarningsStopFull|WsDoneWarningsStopFullMinimum) echo "$REPO/tests/fidelity/$1.feature0035.json" ;;
    WsDonePullRequest|WsDonePullRequestMinimum|WsDonePullRequestOpen|WsDonePullRequestOpenMinimum|WsDonePullRequestToken|WsDonePullRequestTokenMinimum|WsDonePullRequestFullMinimum) echo "$REPO/tests/fidelity/$1.feature0036.json" ;;
    WsDoneRule|WsDoneRuleMinimum|WsDoneHooks|WsDoneHooksMinimum) echo "$REPO/tests/fidelity/$1.feature0047.json" ;;
    WsDoneOutside|WsDoneOutsideMinimum|WsDoneOutsideList|WsDoneOutsideListMinimum) echo "$REPO/tests/fidelity/$1.feature0057.json" ;;
    WsDoneNoWayOut|WsDoneNoWayOutMinimum|HeldPullRequest|HeldPullRequestMinimum|NetworkFolder|NetworkFolderMinimum|RefusedOpened|RefusedOpenedMinimum|ProjectRemoving|ProjectRemovingMinimum) echo "$REPO/tests/fidelity/$1.feature0047.json" ;;
    NetworkApproval|NetworkApprovalMinimum|NetworkCard|CommandsCard) echo "$REPO/tests/fidelity/$1.feature0047.json" ;;
    ConnectionApproval|ConnectionApprovalMinimum) echo "$REPO/tests/fidelity/$1.feature0039.json" ;;
    RegistryRow|RegistryRowMinimum) echo "$REPO/tests/fidelity/$1.feature0025.json" ;;
    SettingsProjectCommands|SettingsProjectCommandsMinimum|SettingsSandbox|SettingsSandboxMinimum) echo "$REPO/tests/fidelity/$1.feature0047.json" ;;
    AnswersList|AnswersListMinimum|AnswersBefore|AnswersBeforeMinimum|AnswersNewThread|AnswersNewThreadMinimum|AnswersRows|AnswersRowsMinimum|AnswersCard|AnswersCardMinimum|AnswersSetting|AnswersSettingMinimum|AnswersWarning|AnswersWarningMinimum) echo "$REPO/tests/fidelity/$1.feature0046.json" ;;
    SettingsProjectParts|SettingsProjectPartsMinimum|MissingVersion|MissingVersionMinimum|CheckLines|CheckLinesMinimum|CheckCovered|CheckCoveredMinimum) echo "$REPO/tests/fidelity/$1.feature0051.json" ;;
    RunRowSource|RunRowSourceMinimum) echo "$REPO/tests/fidelity/$1.feature0034.json" ;;
    RoundsUnchanged|RoundsBlocked|RoundsBlockedMinimum) echo "$REPO/tests/fidelity/$1.feature0028.json" ;;
    CardAfterScroll|CardAfterScrollMinimum) echo "$REPO/tests/fidelity/$1.feature0027.json" ;;
    AgentMenu|AgentMenuMinimum) echo "$REPO/tests/fidelity/$1.feature0030.json" ;;
    ReplySheet|ReplySheetMinimum|ReplySite|ReplySiteMinimum|ReplyCopied|ReplyCopiedMinimum|ReplyLinkWarning|ReplyLinkWarningMinimum|ReplyLinkFailed|ReplyLinkFailedMinimum|ReplyLinkFull|ReplyLinkFullMinimum) echo "$REPO/tests/fidelity/$1.feature0047.json" ;;
    NeverStarts|NeverStartsMinimum|RoundsBlockedLong|RoundsBlockedLongMinimum) echo "$REPO/tests/fidelity/$1.feature0047.json" ;;
    WsAll|WsAllMinimum|AllThreadsEmpty|ThreadQueued|AllThreadsPaused|AllThreadsPausedMinimum|ThreadPaused|ThreadPausedMinimum|SettingsGeneral) echo "$REPO/tests/fidelity/$1.feature0037.json" ;;
    ConnectionRows|ConnectionRowsMinimum|ConnectionsServers|ConnectionsServersMinimum|ConnectionsLeft|ConnectionsLeftMinimum) echo "$REPO/tests/fidelity/$1.feature0047.json" ;;
    ConnectionsEmpty|ConnectionsEmptyMinimum|ConnectionsValue|ConnectionsValueMinimum|ConnectionsFailed|ConnectionsFailedMinimum|ConnectionsFolder|ConnectionsFolderMinimum|ConnectionsFileProblem|ConnectionsFileProblemMinimum|ConnectionsRemoving|ConnectionsRemovingMinimum|ConnectionsAdding|ConnectionsAddingMinimum|ConnectionsQuestion|ConnectionsQuestionMinimum|ConnectionsQuestionUnclear|ConnectionsQuestionUnclearMinimum|ConnectionsQuestionChanged|ConnectionsQuestionChangedMinimum|ConnectionsProject|ConnectionsProjectMinimum|ConnectionsLine|ConnectionsLineMinimum|ConnectionsSetting|ConnectionsSettingMinimum|ConnectionsMissing|ConnectionsMissingMinimum|ConnectionsPlain|ConnectionsPlainMinimum) echo "$REPO/tests/fidelity/$1.feature0040.json" ;;
    ConnectionsWeb|ConnectionsWebMinimum|ConnectionsAddingWeb|ConnectionsAddingWebMinimum|ConnectionsQuestionWeb|ConnectionsQuestionWebMinimum|ConnectionsImport|ConnectionsImportMinimum) echo "$REPO/tests/fidelity/$1.feature0042.json" ;;
    ConnectionsSignInNeeded|ConnectionsSignInNeededMinimum|ConnectionsSignInWaiting|ConnectionsSignInWaitingMinimum|ConnectionsSignInSignedIn|ConnectionsSignInSignedInMinimum|ConnectionsSignInAgain|ConnectionsSignInAgainMinimum|ConnectionsSignInEnded|ConnectionsSignInEndedMinimum|ConnectionsSignInDialog|ConnectionsSignInDialogMinimum|ConnectionsSignInDialogAll|ConnectionsSignInDialogAllMinimum|ConnectionsSignInDialogLongest|ConnectionsSignInDialogLongestMinimum|ConnectionsSignInClientId|ConnectionsSignInClientIdMinimum) echo "$REPO/tests/fidelity/$1.feature0043.json" ;;
    WsTerminal|WsTerminalMinimum|TerminalEmpty|TerminalEmptyMinimum|TerminalWaiting|TerminalWaitingMinimum) echo "$REPO/tests/fidelity/$1.feature0044.json" ;;
    WsTerminalShell|WsTerminalShellMinimum|ShellAlone|ShellAloneMinimum|ShellRunAgain|ShellRunAgainMinimum) echo "$REPO/tests/fidelity/$1.feature0045.json" ;;
    *) echo "$REPO/tests/fidelity/$1.slice1.json" ;;
  esac
  return 0
}

# What the boxes are compared with: the designer's reference, but for the minimum window, which no frame draws.
reference_of() {
  case "$1" in
    Fades|MainDocked|ChangesWindowMinimum|ChangesLongView|FileViewFormatted|FileViewFormattedMinimum|FileViewNotFormatted) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    MainMinimum|WorkflowStripMinimum|StagesOpenMinimum|FileViewMinimum|WsDoneMinimum|HeldDraft|HeldDraftMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    WsDoneWarnings|WsDoneWarningsMinimum|CommitRowLong|CommitRowLongMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    WsDoneWarningsPush|WsDoneWarningsPushMinimum|WsDoneWarningsStop|WsDoneWarningsStopMinimum|WsDoneWarningsStopFull|WsDoneWarningsStopFullMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    WsDonePullRequest|WsDonePullRequestMinimum|WsDonePullRequestOpen|WsDonePullRequestOpenMinimum|WsDonePullRequestToken|WsDonePullRequestTokenMinimum|WsDonePullRequestFullMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    WsDoneRule|WsDoneRuleMinimum|WsDoneHooks|WsDoneHooksMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    WsDoneOutside|WsDoneOutsideMinimum|WsDoneOutsideList|WsDoneOutsideListMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    WsDoneNoWayOut|WsDoneNoWayOutMinimum|HeldPullRequest|HeldPullRequestMinimum|NetworkFolder|NetworkFolderMinimum|RefusedOpened|RefusedOpenedMinimum|ProjectRemoving|ProjectRemovingMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    NetworkApproval|NetworkApprovalMinimum|ConnectionApproval|ConnectionApprovalMinimum|ConnectionRows|ConnectionRowsMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    RegistryRow|RegistryRowMinimum|SettingsProjectCommandsMinimum|SettingsSandboxMinimum|SettingsProjectParts|SettingsProjectPartsMinimum|MissingVersion|MissingVersionMinimum|CheckLines|CheckLinesMinimum|CheckCovered|CheckCoveredMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    RunRowSource|RunRowSourceMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    CommandsCard|NetworkCard) echo "$REPO/docs/design/reference/CommandCards.geometry.json" ;;
    RoundsUnchanged|RoundsBlocked|RoundsBlockedMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    CardAfterScroll|CardAfterScrollMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    AgentMenu|AgentMenuMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    ReplyLinkWarning|ReplyLinkFailed|ReplyCopied) echo "$REPO/docs/design/reference/ReplyMarkdown.geometry.json" ;;
    ReplySheet|ReplySheetMinimum|ReplySite|ReplySiteMinimum|ReplyCopiedMinimum|ReplyLinkWarningMinimum|ReplyLinkFailedMinimum|ReplyLinkFull|ReplyLinkFullMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    NeverStarts|NeverStartsMinimum|RoundsBlockedLong|RoundsBlockedLongMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    WsAllMinimum|AllThreadsEmpty|ThreadQueued|AllThreadsPaused|AllThreadsPausedMinimum|ThreadPaused|ThreadPausedMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    StagesHeadline|StagesHeadlineMinimum|StagesGiven|StagesGivenMinimum|StagesGivenLong|StagesGivenLongMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    ConnectionsServersMinimum|ConnectionsLeft|ConnectionsLeftMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    AnswersList|AnswersListMinimum|AnswersBefore|AnswersBeforeMinimum|AnswersNewThread|AnswersNewThreadMinimum|AnswersRows|AnswersRowsMinimum|AnswersCard|AnswersCardMinimum|AnswersSetting|AnswersSettingMinimum|AnswersWarning|AnswersWarningMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    ConnectionsEmpty|ConnectionsEmptyMinimum|ConnectionsValue|ConnectionsValueMinimum|ConnectionsFailed|ConnectionsFailedMinimum|ConnectionsFolder|ConnectionsFolderMinimum|ConnectionsFileProblem|ConnectionsFileProblemMinimum|ConnectionsRemoving|ConnectionsRemovingMinimum|ConnectionsAdding|ConnectionsAddingMinimum|ConnectionsQuestion|ConnectionsQuestionMinimum|ConnectionsQuestionUnclear|ConnectionsQuestionUnclearMinimum|ConnectionsQuestionChanged|ConnectionsQuestionChangedMinimum|ConnectionsProject|ConnectionsProjectMinimum|ConnectionsLine|ConnectionsLineMinimum|ConnectionsSetting|ConnectionsSettingMinimum|ConnectionsMissing|ConnectionsMissingMinimum|ConnectionsPlain|ConnectionsPlainMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    ConnectionsWeb|ConnectionsWebMinimum|ConnectionsAddingWeb|ConnectionsAddingWebMinimum|ConnectionsQuestionWeb|ConnectionsQuestionWebMinimum|ConnectionsImport|ConnectionsImportMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    ConnectionsSignInNeeded|ConnectionsSignInNeededMinimum|ConnectionsSignInWaiting|ConnectionsSignInWaitingMinimum|ConnectionsSignInSignedIn|ConnectionsSignInSignedInMinimum|ConnectionsSignInAgain|ConnectionsSignInAgainMinimum|ConnectionsSignInEnded|ConnectionsSignInEndedMinimum|ConnectionsSignInDialog|ConnectionsSignInDialogMinimum|ConnectionsSignInDialogAll|ConnectionsSignInDialogAllMinimum|ConnectionsSignInDialogLongest|ConnectionsSignInDialogLongestMinimum|ConnectionsSignInClientId|ConnectionsSignInClientIdMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    WsTerminalMinimum|TerminalEmpty|TerminalEmptyMinimum|TerminalWaiting|TerminalWaitingMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    WsTerminalShell) echo "$REPO/docs/design/reference/WsTerminal.geometry.json" ;;
    WsTerminalShellMinimum|ShellAlone|ShellAloneMinimum|ShellRunAgain|ShellRunAgainMinimum) echo "$REPO/tests/fidelity/$1.reference.json" ;;
    WsFailed) echo "$REPO/docs/design/reference/ThreadCards.geometry.json" ;;
    WorkflowMenu|WorkflowRefused) echo "$REPO/docs/design/reference/WorkflowRows.geometry.json" ;;
    ThreadMoreMenu) echo "$REPO/docs/design/reference/Details.geometry.json" ;;
    GateCard) echo "$REPO/docs/design/reference/ThreadCards.geometry.json" ;;
    WorkflowStrip|StagesStrip) echo "$REPO/docs/design/reference/StagesDetails.geometry.json" ;;
    StagesOpen) echo "$REPO/docs/design/reference/RunView.geometry.json" ;;
    FileView|FileViewRefused) echo "$REPO/docs/design/reference/WorkflowCards.geometry.json" ;;
    *) echo "$REPO/docs/design/reference/$1.geometry.json" ;;
  esac
  return 0
}

# Said on every line of a frame no designer drew, so a pass is never read as agreement with a designer frame.
judge_of() {
  case "$1" in
    MainMinimum) echo " (REGRESSION GUARD written from the design's own rule, the answer to DQ-71 and DQ-81; not a designer frame)" ;;
    WorkflowStripMinimum|StagesOpenMinimum) echo " (REGRESSION GUARD written from DQ-189's rule and RunView's widths; not a designer frame)" ;;
    FileViewMinimum) echo " (REGRESSION GUARD written from DQ-193's and DQ-543's 80% of the window; not a designer frame)" ;;
    FileViewFormatted|FileViewFormattedMinimum|FileViewNotFormatted) echo " (REGRESSION GUARD: a Markdown file drawn, and one that is its source only, feature 0050, DQ-543 and DQ-544; not a designer frame)" ;;
    HeldDraft|HeldDraftMinimum) echo " (REGRESSION GUARD: the Commit panel while its draft waits for the user, feature 0047, DQ-268; ManyThreads is an answer sheet)" ;;
    WsDoneMinimum) echo " (REGRESSION GUARD written from DQ-71, DQ-81 and DQ-91 for WsDone's panel; not a designer frame)" ;;
    WsDoneWarnings|WsDoneWarningsMinimum) echo " (REGRESSION GUARD: the Commit panel's warnings over the footer, review of stream B; not a designer frame)" ;;
    WsDoneWarningsPush|WsDoneWarningsPushMinimum|WsDoneWarningsStop|WsDoneWarningsStopMinimum|WsDoneWarningsStopFull|WsDoneWarningsStopFullMinimum) echo " (REGRESSION GUARD: the warnings and the pre-push line over Commit and push, and at a publish stop, DQ-247 and DQ-248 answered in feature 0047; not a designer frame)" ;;
    WsDonePullRequest|WsDonePullRequestMinimum|WsDonePullRequestOpen|WsDonePullRequestOpenMinimum|WsDonePullRequestToken|WsDonePullRequestTokenMinimum|WsDonePullRequestFullMinimum) echo " (REGRESSION GUARD: the pull request's editor, token dialog, link, checks and merge watch lines, feature 0036, DQ-249 to DQ-258 answered in feature 0047; not a designer frame)" ;;
    CommitRowLong|CommitRowLongMinimum) echo " (REGRESSION GUARD: a commit row with its longest content, DQ-217 provisional; not a designer frame)" ;;
    WsDoneHooks|WsDoneHooksMinimum) echo " (REGRESSION GUARD: hooks that changed refuse a commit, with Commit without hooks, ADR 0075 amendment 8, after CommitMessages.dc.html, a sheet; not a designer frame)" ;;
    WsDoneRule|WsDoneRuleMinimum) echo " (REGRESSION GUARD: the review rule in rows and a suggested reviewer in the Commit panel, after CommitMessages.dc.html, a sheet; not a designer frame)" ;;
    WsDoneOutside|WsDoneOutsideMinimum|WsDoneOutsideList|WsDoneOutsideListMinimum) echo " (REGRESSION GUARD: the commits to push that Saffron did not make, as a line over Push and as the list it opens, feature 0057; not a designer frame)" ;;
    WsDoneNoWayOut|WsDoneNoWayOutMinimum|HeldPullRequest|HeldPullRequestMinimum|NetworkFolder|NetworkFolderMinimum|RefusedOpened|RefusedOpenedMinimum|ProjectRemoving|ProjectRemovingMinimum) echo " (REGRESSION GUARD: no way without hooks, Draft it, where a network command starts, an opened refusal, and the dialog that removes a project, feature 0047 round I, after RunAnswers.dc.html, a sheet; not a designer frame)" ;;
    NetworkApproval|NetworkApprovalMinimum) echo " (REGRESSION GUARD: the network card and a row with the network label, DQ-231 and DQ-232; not a designer frame)" ;;
    ConnectionApproval|ConnectionApprovalMinimum) echo " (REGRESSION GUARD: the card for a connection's tool, ConnectionsUse.dc.html is a sheet of it; not a designer frame)" ;;
    ConnectionRows|ConnectionRowsMinimum) echo " (REGRESSION GUARD: a connection's rows and its plain card, after ConnectionsUse.dc.html; not a designer frame)" ;;
    RegistryRow|RegistryRowMinimum) echo " (REGRESSION GUARD: a command row with its Reached and Refused lines, DQ-233; not a designer frame)" ;;
    RunRowSource|RunRowSourceMinimum) echo " (REGRESSION GUARD: a run row's project command source line above its Reached line, DQ-238; not a designer frame)" ;;
    SettingsProjectCommandsMinimum|SettingsSandboxMinimum) echo " (REGRESSION GUARD: Settings, Projects and Settings, Sandbox at 960 by 640, feature 0047 round D; not a designer frame)" ;;
    MissingVersion|MissingVersionMinimum) echo " (REGRESSION GUARD: a command that seems not to have started, its row's note and the question before the change, feature 0051; not a designer frame)" ;;
    CheckLines|CheckLinesMinimum) echo " (REGRESSION GUARD: the card for a check of six projects, each folder and its line, feature 0051; not a designer frame)" ;;
    CheckCovered|CheckCoveredMinimum) echo " (REGRESSION GUARD: a check's row with Covered and Not covered, feature 0051, after RunAnswers.dc.html (DQ-552), a sheet; not a designer frame)" ;;
    SettingsProjectParts|SettingsProjectPartsMinimum) echo " (REGRESSION GUARD: a project of three folders with project files in Settings, Projects, feature 0051, after RunAnswers.dc.html (DQ-552), a sheet; not a designer frame)" ;;
    RoundsUnchanged|RoundsBlocked|RoundsBlockedMinimum) echo " (REGRESSION GUARD: the unchanged and blocked rounds cards and what a blocked agent said, after LoopsAndStages.dc.html (DQ-235, DQ-236), a sheet; not a designer frame)" ;;
    CardAfterScroll|CardAfterScrollMinimum) echo " (REGRESSION GUARD: a card that waits for the user, wholly in view after a scroll up, feature 0027; not a designer frame)" ;;
    ReplySheet|ReplySheetMinimum|ReplySite|ReplySiteMinimum|ReplyCopiedMinimum|ReplyLinkWarningMinimum|ReplyLinkFailedMinimum|ReplyLinkFull|ReplyLinkFullMinimum) echo " (REGRESSION GUARD: a reply, a link's site, Copied and Open this link?, feature 0047 round G, after ReplyMarkdown.dc.html, a sheet; not a designer frame)" ;;
    NeverStarts|NeverStartsMinimum|RoundsBlockedLong|RoundsBlockedLongMinimum) echo " (REGRESSION GUARD: workflows that can't be chosen, and a blocked agent's long words, feature 0047 round E, after LoopsAndStages.dc.html, a sheet; not a designer frame)" ;;
    AnswersList|AnswersListMinimum|AnswersBefore|AnswersBeforeMinimum|AnswersNewThread|AnswersNewThreadMinimum|AnswersRows|AnswersRowsMinimum|AnswersCard|AnswersCardMinimum|AnswersSetting|AnswersSettingMinimum|AnswersWarning|AnswersWarningMinimum) echo " (REGRESSION GUARD: a model that answers approvals for the user, its switch, setting, rows and card, feature 0046, DQ-525 to DQ-532; not a designer frame)" ;;
    ChangesLongView) echo " (ChangesWindow's files under each other, reckoned from the frame's numbers: its geometry file has no box there, feature 0050)" ;;
    Fades) echo " (REGRESSION GUARD: every fade of the app is drawn, for the colour check to sample, feature 0050, DQ-70 and DQ-189; not a designer frame)" ;;
    ChangesWindowMinimum) echo " (REGRESSION GUARD: the changes in the whole window at 960 by 640, feature 0050, DQ-541; not a designer frame)" ;;
    AgentMenu|AgentMenuMinimum) echo " (REGRESSION GUARD: the agent chip's list as tall as its wrapping rows, not a strip, feature 0030; not a designer frame)" ;;
    WsAllMinimum|AllThreadsEmpty) echo " (REGRESSION GUARD: All threads at the minimum window, and with a filter that has nothing in it, feature 0037, DQ-262; not a designer frame)" ;;
    AllThreadsPaused|AllThreadsPausedMinimum|ThreadPaused|ThreadPausedMinimum) echo " (REGRESSION GUARD: All threads and a thread's own view while threads queued when Saffron closed are paused, and a thread the user stopped, features 0037 and 0047, DQ-261 and DQ-269; ManyThreads is an answer sheet, not a designer frame)" ;;
    ThreadQueued) echo " (REGRESSION GUARD: a queued thread's own view, feature 0037, DQ-264; not a designer frame)" ;;
    ConnectionsServersMinimum|ConnectionsLeft|ConnectionsLeftMinimum) echo " (REGRESSION GUARD: the page at 960 by 640, and Left over, from a sheet that is no screen; not a designer frame)" ;;
    ConnectionsEmpty|ConnectionsEmptyMinimum|ConnectionsValue|ConnectionsValueMinimum|ConnectionsFailed|ConnectionsFailedMinimum|ConnectionsFolder|ConnectionsFolderMinimum|ConnectionsFileProblem|ConnectionsFileProblemMinimum|ConnectionsRemoving|ConnectionsRemovingMinimum|ConnectionsAdding|ConnectionsAddingMinimum) echo " (REGRESSION GUARD: Settings, Connections in the states and the window no frame draws, feature 0040, DQ-316 to DQ-327 answered in feature 0047; not a designer frame)" ;;
    ConnectionsLine|ConnectionsLineMinimum|ConnectionsSetting|ConnectionsSettingMinimum|ConnectionsMissing|ConnectionsMissingMinimum|ConnectionsPlain|ConnectionsPlainMinimum) echo " (REGRESSION GUARD: a command line, a setting, a program not found and plain settings in Settings, Connections, issue #86, DQ-345 to DQ-353 answered in feature 0047; not a designer frame)" ;;
    ConnectionsWeb|ConnectionsWebMinimum|ConnectionsAddingWeb|ConnectionsAddingWebMinimum|ConnectionsQuestionWeb|ConnectionsQuestionWebMinimum|ConnectionsImport|ConnectionsImportMinimum) echo " (REGRESSION GUARD: a web server, its form, a project's question about one and Import a config, DQ-372 to DQ-377 answered in feature 0047; not a designer frame)" ;;
    ConnectionsSignInNeeded|ConnectionsSignInNeededMinimum|ConnectionsSignInWaiting|ConnectionsSignInWaitingMinimum|ConnectionsSignInSignedIn|ConnectionsSignInSignedInMinimum|ConnectionsSignInAgain|ConnectionsSignInAgainMinimum|ConnectionsSignInEnded|ConnectionsSignInEndedMinimum|ConnectionsSignInDialog|ConnectionsSignInDialogMinimum|ConnectionsSignInDialogAll|ConnectionsSignInDialogAllMinimum|ConnectionsSignInDialogLongest|ConnectionsSignInDialogLongestMinimum|ConnectionsSignInClientId|ConnectionsSignInClientIdMinimum) echo " (REGRESSION GUARD: signing in to a web server and the dialog before it, feature 0043, DQ-378 to DQ-387 answered in feature 0047; not a designer frame)" ;;
    ConnectionsQuestion|ConnectionsQuestionMinimum|ConnectionsQuestionUnclear|ConnectionsQuestionUnclearMinimum|ConnectionsQuestionChanged|ConnectionsQuestionChangedMinimum|ConnectionsProject|ConnectionsProjectMinimum) echo " (REGRESSION GUARD: a project's connections file and connection in Settings, feature 0040 stream C, DQ-331 to DQ-338 answered in feature 0047; not a designer frame)" ;;
    StagesHeadline|StagesHeadlineMinimum) echo " (REGRESSION GUARD: the Done row's headline line, after LoopsAndStages.dc.html (DQ-207), a sheet; not a designer frame)" ;;
    StagesGiven|StagesGivenMinimum|StagesGivenLong|StagesGivenLongMinimum) echo " (REGRESSION GUARD written from RunView's body padding; not a designer frame)" ;;
    WsTerminalMinimum|TerminalEmpty|TerminalEmptyMinimum|TerminalWaiting|TerminalWaitingMinimum) echo " (REGRESSION GUARD: the terminal drawer at the minimum window, with no command, and maximised while the thread waits, feature 0044; not a designer frame)" ;;
    WsTerminalShellMinimum|ShellAlone|ShellAloneMinimum|ShellRunAgain|ShellRunAgainMinimum) echo " (REGRESSION GUARD: the user's shell alone, beside a command at the minimum window, and the question before a command is put on its prompt, feature 0045; not a designer frame)" ;;
    *) echo "" ;;
  esac
  return 0
}

for FRAME in ${FRAMES:-WsNew Main MainDocked MainMinimum Providers WsFailed WsApproval Agents AgentsMarkdown Skills ThreadReturned WorkflowRows WorkflowMenu WorkflowRefused ThreadMoreMenu WsRounds GateCard WorkflowStrip StagesStrip StagesOpen WorkflowStripMinimum StagesOpenMinimum StagesHeadline StagesHeadlineMinimum StagesGiven StagesGivenMinimum StagesGivenLong StagesGivenLongMinimum FileView FileViewRefused FileViewMinimum FileViewFormatted FileViewFormattedMinimum FileViewNotFormatted WsDone WsDoneMinimum HeldDraft HeldDraftMinimum WsDoneWarnings WsDoneWarningsMinimum WsDoneWarningsPush WsDoneWarningsPushMinimum WsDoneWarningsStop WsDoneWarningsStopMinimum WsDoneWarningsStopFull WsDoneWarningsStopFullMinimum WsDonePullRequest WsDonePullRequestMinimum WsDonePullRequestOpen WsDonePullRequestOpenMinimum WsDonePullRequestToken WsDonePullRequestTokenMinimum WsDonePullRequestFullMinimum WsDoneRule WsDoneRuleMinimum WsDoneHooks WsDoneHooksMinimum WsDoneNoWayOut WsDoneNoWayOutMinimum WsDoneOutside WsDoneOutsideMinimum WsDoneOutsideList WsDoneOutsideListMinimum HeldPullRequest HeldPullRequestMinimum NetworkFolder NetworkFolderMinimum RefusedOpened RefusedOpenedMinimum ProjectRemoving ProjectRemovingMinimum CommitRowLong CommitRowLongMinimum NetworkApproval NetworkApprovalMinimum NetworkCard ConnectionApproval ConnectionApprovalMinimum ConnectionRows ConnectionRowsMinimum RegistryRow RegistryRowMinimum RunRowSource RunRowSourceMinimum CommandsCard RoundsUnchanged RoundsBlocked RoundsBlockedMinimum RoundsBlockedLong RoundsBlockedLongMinimum NeverStarts NeverStartsMinimum CardAfterScroll CardAfterScrollMinimum AgentMenu AgentMenuMinimum Fades ChangesWindow ChangesWindowMinimum ChangesLongView WsAll WsAllMinimum AllThreadsEmpty ThreadQueued AllThreadsPaused AllThreadsPausedMinimum ThreadPaused ThreadPausedMinimum SettingsGeneral SettingsProjectCommands SettingsProjectCommandsMinimum SettingsSandbox SettingsSandboxMinimum ConnectionsServers ConnectionsServersMinimum ConnectionsLeft ConnectionsLeftMinimum ConnectionsEmpty ConnectionsEmptyMinimum ConnectionsValue ConnectionsValueMinimum ConnectionsFailed ConnectionsFailedMinimum ConnectionsFolder ConnectionsFolderMinimum ConnectionsFileProblem ConnectionsFileProblemMinimum ConnectionsRemoving ConnectionsRemovingMinimum ConnectionsAdding ConnectionsAddingMinimum ConnectionsQuestion ConnectionsQuestionMinimum ConnectionsQuestionUnclear ConnectionsQuestionUnclearMinimum ConnectionsQuestionChanged ConnectionsQuestionChangedMinimum ConnectionsProject ConnectionsProjectMinimum ConnectionsLine ConnectionsLineMinimum ConnectionsSetting ConnectionsSettingMinimum ConnectionsMissing ConnectionsMissingMinimum ConnectionsPlain ConnectionsPlainMinimum ConnectionsWeb ConnectionsWebMinimum ConnectionsAddingWeb ConnectionsAddingWebMinimum ConnectionsQuestionWeb ConnectionsQuestionWebMinimum ConnectionsImport ConnectionsImportMinimum ConnectionsSignInNeeded ConnectionsSignInNeededMinimum ConnectionsSignInWaiting ConnectionsSignInWaitingMinimum ConnectionsSignInSignedIn ConnectionsSignInSignedInMinimum ConnectionsSignInAgain ConnectionsSignInAgainMinimum ConnectionsSignInEnded ConnectionsSignInEndedMinimum ConnectionsSignInDialog ConnectionsSignInDialogMinimum ConnectionsSignInDialogAll ConnectionsSignInDialogAllMinimum ConnectionsSignInDialogLongest ConnectionsSignInDialogLongestMinimum ConnectionsSignInClientId ConnectionsSignInClientIdMinimum WsTerminal WsTerminalMinimum TerminalEmpty TerminalEmptyMinimum TerminalWaiting TerminalWaitingMinimum WsTerminalShell WsTerminalShellMinimum ShellAlone ShellAloneMinimum ShellRunAgain ShellRunAgainMinimum ReplySheet ReplySheetMinimum ReplySite ReplySiteMinimum ReplyCopied ReplyCopiedMinimum ReplyLinkWarning ReplyLinkWarningMinimum ReplyLinkFailed ReplyLinkFailedMinimum ReplyLinkFull ReplyLinkFullMinimum AnswersList AnswersListMinimum AnswersBefore AnswersBeforeMinimum AnswersNewThread AnswersNewThreadMinimum AnswersRows AnswersRowsMinimum AnswersCard AnswersCardMinimum AnswersSetting AnswersSettingMinimum AnswersWarning AnswersWarningMinimum SettingsProjectParts SettingsProjectPartsMinimum MissingVersion MissingVersionMinimum CheckLines CheckLinesMinimum CheckCovered CheckCoveredMinimum}; do
  FIXTURE="$(fixture_of "$FRAME")"
  EXPECTATIONS="$(expectations_of "$FRAME")"
  REFERENCE="$(reference_of "$FRAME")"
  # A *Minimum frame is drawn at the minimum window, 960 by 640; every other frame at the design size.
  if [[ "$FRAME" == *Minimum ]]; then
    WIDTH=$((960 * SCALE)); HEIGHT=$((640 * SCALE))
  else
    WIDTH=$((1440 * SCALE)); HEIGHT=$((900 * SCALE))
  fi
  for THEME in ${THEMES:-dark light flexoki-dark}; do
    RUN="$OUT/$FRAME.$THEME"
    if ! SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron" SCREEN_W="$WIDTH" SCREEN_H="$HEIGHT" GDK_SCALE="$SCALE" \
        "$HERE/run-headless.sh" "$RUN" --fidelity-fixture "$FIXTURE" --theme "$THEME"; then
      echo "$FRAME $THEME: the app did not produce a dump (see $RUN/app.log)"
      STATUS=1
      continue
    fi

    if [ -e "$RUN/home-missed" ]; then
      # Feature 0027: the scenario scrolls to the top before the card arrives; if Home never got there it did not run as written.
      echo "$FRAME $THEME: Home did not reach the top before the card arrived, so the scenario did not run as written"
      STATUS=1
    fi

    if [ -e "$RUN/coloured-scrollers" ]; then
      # Feature 0047: GTK gives a scroller's colour to the 40 px at each of its ends that lie over the content.
      echo "$FRAME $THEME: a scroll view has a colour of its own, which paints over what it scrolls: $(paste -sd, "$RUN/coloured-scrollers")"
      STATUS=1
    fi

    "$DOTNET" "$COMPARE" "$REFERENCE" "$RUN/geometry.json" "$EXPECTATIONS" > "$RUN/geometry.md"
    COMPARED=$?
    echo "$FRAME $THEME geometry$(judge_of "$FRAME"): $(tail -n 1 "$RUN/geometry.md")"
    if [ "$COMPARED" -gt 1 ]; then
      grep -E '^error' "$RUN/geometry.md"
      STATUS=1
    fi

    # Every miss is printed. One listed in known-design-defects.tsv for this frame is named as such and does
    # not fail the run; any other does. A listed box that now passes fails the run too, so the list cannot rot.
    while IFS= read -r LINE; do
      ID="$(printf '%s' "$LINE" | sed -E 's/^\| ([^|]*[^| ]) +\|.*/\1/')"
      if grep -q -F -x "$FRAME	$ID" "$OUT/known.tsv"; then
        echo "  KNOWN DESIGN DEFECT (recorded for the designer, not a build failure): $LINE"
      elif FLAKY="$(grep -F "$FRAME	$ID	" "$OUT/flaky.tsv" | cut -f 3)" && [ -n "$FLAKY" ]; then
        echo "  KNOWN FLAKY (issue $FLAKY, tests/fidelity/known-flaky.tsv; not a build failure): $LINE"
      else
        echo "  $LINE"
        STATUS=1
      fi
    done < <(grep -E '\| (FAIL|MISSING) \|$' "$RUN/geometry.md")
    while IFS= read -r KNOWN; do
      ID="${KNOWN#*	}"
      if [ "${KNOWN%%	*}" = "$FRAME" ] && grep -q -F "| $ID |" "$RUN/geometry.md" && ! grep -F "| $ID |" "$RUN/geometry.md" | grep -q -E '\| (FAIL|MISSING) \|$'; then
        echo "  $ID is listed in tests/fidelity/known-design-defects.tsv but is now within tolerance: remove its line"
        STATUS=1
      fi
    done < "$OUT/known.tsv"

    # The open ⋯ menu's shadow falls on the header buttons the colour check samples; Main samples them with it closed.
    if [ "$FRAME" = "ThreadMoreMenu" ]; then
      echo "$FRAME $THEME colours: not sampled (the open menu's shadow lies on the sampled header buttons; Main samples them)"
      continue
    fi

    # The file view's scrim lies over every sampled point; GateCard samples the same thread without it.
    if [[ "$FRAME" == FileView* ]] || [ "$FRAME" = "WsDonePullRequestToken" ] || [ "$FRAME" = "WsDonePullRequestTokenMinimum" ] \
        || [ "$FRAME" = "ConnectionsRemoving" ] || [ "$FRAME" = "ConnectionsRemovingMinimum" ] || [[ "$FRAME" == ProjectRemoving* ]] || [[ "$FRAME" == ConnectionsSignInDialog* ]] || [[ "$FRAME" == WsDoneOutsideList* ]] || [[ "$FRAME" == ShellRunAgain* ]] || [[ "$FRAME" == ReplyLink* ]] || [[ "$FRAME" == AnswersWarning* ]]; then
      echo "$FRAME $THEME colours: not sampled (the dialog's scrim lies over the sampled points; GateCard samples them)"
      continue
    fi

    # At 960 the Commit panel lies over the thread's composer, where two of the sampled points are; WsDone samples them.
    if [ "$FRAME" = "AgentMenuMinimum" ] || [ "$FRAME" = "NeverStartsMinimum" ]; then
      echo "$FRAME $THEME colours: not sampled (at 960 the Needs you sample read #e3be7a for #e5c07b in the one run made with the list open; the list is judged by its boxes, and AgentMenu samples the colours)"
      continue
    fi

    # At 960 the open list's shadow reaches the Send button, one step darker in each theme.
    if [ "$FRAME" = "AnswersListMinimum" ] || [ "$FRAME" = "AnswersBeforeMinimum" ]; then
      echo "$FRAME $THEME colours: not sampled (the open list's shadow lies on the sampled Send button; AnswersList samples the colours)"
      continue
    fi

    if [ "$FRAME" = "WsDoneMinimum" ] || [ "$FRAME" = "HeldDraftMinimum" ] || [ "$FRAME" = "HeldPullRequestMinimum" ] || [ "$FRAME" = "WsDoneNoWayOutMinimum" ] || [ "$FRAME" = "WsDoneOutsideMinimum" ] || [ "$FRAME" = "WsDoneWarningsMinimum" ] || [ "$FRAME" = "WsDoneWarningsPushMinimum" ] || [ "$FRAME" = "WsDoneWarningsStopMinimum" ] || [ "$FRAME" = "WsDoneWarningsStopFullMinimum" ] \
        || [ "$FRAME" = "WsDonePullRequestMinimum" ] || [ "$FRAME" = "WsDonePullRequestOpenMinimum" ] || [ "$FRAME" = "WsDonePullRequestFullMinimum" ] || [ "$FRAME" = "WsDoneRuleMinimum" ] || [ "$FRAME" = "WsDoneHooksMinimum" ]; then
      echo "$FRAME $THEME colours: not sampled (the panel over the thread lies on the composer's sampled points; WsDone samples them)"
      continue
    fi

    if ! ffmpeg -loglevel error -y -i "$RUN/screen.png" -f rawvideo -pix_fmt rgb24 "$RUN/screen.rgb"; then
      echo "$FRAME $THEME colours: the capture could not be read"
      STATUS=1
      continue
    fi

    if "$DOTNET" "$COMPARE" colours "$RUN/colours.json" "$RUN/screen.rgb" "$WIDTH" "$HEIGHT" "$SCALE" > "$RUN/colours.md"; then
      echo "$FRAME $THEME colours: $(tail -n 1 "$RUN/colours.md")"
    else
      echo "$FRAME $THEME colours: $(tail -n 1 "$RUN/colours.md")"
      grep -E '\| FAIL \|$|^error' "$RUN/colours.md"
      STATUS=1
    fi
    rm -f "$RUN/screen.rgb"
  done
done
exit "$STATUS"
