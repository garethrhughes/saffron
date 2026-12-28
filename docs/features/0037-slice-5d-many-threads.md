# 0037 — Slice 5d: many threads (the running cap, the queue, All threads, notifications)

**Date:** 2026-12-22
**Status:** Implemented (2026-12-22). Streams A, B and C and the join, each reviewed until it passed; infosec APPROVED WITH EXCEPTION, its
findings fixed. R-089 and R-090 accepted and PIA 0006 confirmed by the owner, 2026-12-22. Not run yet: the live S5d scenarios, and a real notification on a desktop.
**Source:** [ADR 0063](../decisions/0063-slice-5-in-four-parts.md), 5d's row and point 7. The owner on 2026-12-22: "Run at once" and
"Start by themselves", the second replaced the same day by "Lets change my previous answer, if I re-open the app it pauses until I resume"
(AC-18).
**Decision:** [ADR 0077](../decisions/0077-slice-5d-many-threads.md)
**Builds on:**
- feature 0034 (`ThreadEngine.CommandsCard.cs`: a thread held before its first step, and begun later);
- feature 0029 (`ThreadEngine.Titles.cs`: the short title);
- feature 0003, section 6.5 (`IUserNotifier`, `GioNotifications`).

**Frames:** `WsAll`, `SettingsGeneral` (two rows), `WsStates`; `docs/design/README.md`, section F.

## Summary

At most two threads work at once by default. A new thread over the cap waits in Queued and starts by itself when a slot frees. Threads
still queued when Saffron closes are paused when it opens again, until the user resumes them. All threads shows every thread by what it needs, and is where Saffron opens. A notification says which thread needs you,
finished or failed, and clicking it opens the thread.

## Scope

**In**
- `RunSlots`, the queued start, the queue's loop, Start now, the cap's setting.
- `AllThreadsSelected`, the data All threads draws, and the screen.
- Notifications with title and state, their setting, and `app.open-thread`.
- Settings, General, with two rows.
- Migration `0016_title_source.sql`.

**Out**
- Queueing messages or Retry (owner), and reordering the queue.
- Notifications for checks or a merge.
- `SettingsGeneral`'s other rows (start at login, the tray, data); the command bar.
- macOS and Windows notifications: they keep `NoUserNotifier`.
- "Run another workflow" (issue #27).

## Acceptance criteria

- **AC-1. The slot** (ADR 0077 points 1, 2, 3 and 5).
  - With cap 2 and two threads working, a new Scratchpad thread and a new project thread are both `queued`. With one working, the next
    start works.
  - Two starts made at once with one slot free give one `working` and one `queued`, never two of either. The test holds both starts before
    their claim and releases them together.
  - A start with a slot free but a thread already queued is queued behind it.
  - A start whose write fails gives its slot, or its place, back.
  - A message, Retry, Run it again, an approval's answer, a gate's, a rounds card's and a publish step's each run at once with the cap
    full.
  - The slot follows the state at every writer of `ThreadEntry.State`: `ThreadEngine.cs` (recovery, create, stop, continue, finish),
    `CommandsCard`, `Gates`, `Rounds`, `Publish`, `Permissions` (into `needs_you` and back) and both undo classes. An architecture test
    holds that `State` has one setter and that only it, `Claim` and removal change `RunSlots`.
- **AC-2. A queued thread has begun nothing** (point 6).
  - Its events are its workspace (a project thread), the message, `state_changed` `draft` to `queued`, and the walk. There is no
    `step_started`, the fake provider saw no turn, and `entry.Turn` is null.
  - It is selected, and its draft is cleared, as for any start. Its worktree exists at the base that was chosen.
  - Its title call runs as today. A title that arrives while it is queued is shown and stored.
  - When it begins: `state_changed` `queued` to `working`, then `step_started`, in one write. An agent thread is sent the message it was
    started with (`LastTypedMessageAsync`); a workflow thread is sent its composed step; a `run` or `report` first step sends nothing.
  - Its first turn's snapshot is still the baseline, after a restart too: `AwaitsBaseline` must be set at load for a queued thread, which
    today it is only for the commands card.
- **AC-3. The commands card first** (point 4). A start that asks is `needs_you` with the cap full or not, and holds no slot. Accept and Not
  now both begin it at once.
- **AC-4. Leaving the queue** (point 7).
  - A slot freed by each of these starts the oldest queued thread: a turn done, failed or stopped; an approval, gate, rounds or publish
    stop; a deletion of a working thread; a refused write put back by an undo.
  - With three working threads and cap 2, one finishing starts nothing; the next one does.
  - Provider blocked: threads stay `queued`, `AllThreadsRow.QueueBlock` says why, and they start when the block goes. `RecheckAsync` itself can raise
    `settings.Changed`, so the loop must wake on the block changing, not on every `Changed`. A test counts the passes.
  - The check in a worktree cannot be made (`IsolationNotChecked`): that thread is passed over, and those behind it and new ones begin. It
    keeps its place and begins when git returns (ADR 0077, points 2 and 7 as amended).
  - The provider's block lifted outside Saffron (an unlocked keyring) is found when the window gains focus
    (`SaffronEngine.LookAgainForQueueAsync`), without a prompt.
  - Folder blocked, or a link or another folder in the worktree's place: the thread is `failed` (`WorkspaceMissing`) and the next one starts in the same pass.
  - A refused begin write leaves the thread `queued`, with memory as it was, and does not retry until the next wake.
- **AC-5. Start now** (point 9). `IThreadService.StartNowAsync(ThreadId)` returns a `SendBlock`. It begins the thread over the cap; the setting
  is unchanged and the next start still queues. For a thread not queued it returns `ThreadBusy`. Racing the loop, the thread begins once: one
  `step_started`, one provider turn.
- **AC-6. Restart and quit** (point 8).
  - Quit with one working and two queued: the working one is paused as today, and the queued ones are untouched. The next start begins
    neither (AC-18). After Resume the two run, oldest first; with three queued and cap 2, two start.
  - Quit while the loop is beginning a thread: it is either still `queued` in the store, or a turn that quit stops and waits for. The
    begin checks `lifecycle.IsReady` under the thread's lock, after which `PauseAllAsync` finds the turn. `StopAsync` waits for the loop.
  - The first pass runs only after `MarkReady`.
- **AC-7. Delete, message and pause while queued** (point 10).
  - Delete removes the thread, its place, its worktree as chosen, and its folders. Deleting it as the loop begins it leaves no turn
    running.
  - `SendAsync` and `RetryAsync` return the new `SendBlock.Queued` and store nothing. `ContinueAsync` has no check for `Queued` today and
    would start it. The composer shows a sentence for it; the header offers no Pause.
  - A commit, push or pull request is refused as working: the guards in `ThreadEngine.Commits.cs` already count `Queued`.
- **AC-8. The setting** (point 16). `threads.running_cap` holds 1 to 10; anything else reads as 2, and a write outside the range is refused.
  Raising it from 2 to 3 starts one queued thread. Lowering it stops none.
- **AC-9. The new-thread form.** `NewThreadState` says whether a start now would queue. Its line then says so instead of "Runs now."
  (`RunSentences.RunsLine`), and changes as slots free.
- **AC-10. The selection** (point 11). Saffron opens on All threads whatever was open at quit. With no threads it opens the new Scratchpad form.
  Deleting the open thread shows All threads. Starting a thread selects it. `workspace.selection` is deleted by the migration, and
  nothing writes it.
- **AC-11. What All threads is told.** A new `AllThreadsRow` carries the thread's id, title, project id (null for the Scratchpad), state, reason,
  current step number and name (null for an agent thread), failure kind, whether it can be retried, the queue's block, its latest
  activity, and for a thread that needs the user what it asks for (`Asks`: a command, an edit, another tool, or its project's commands; from
  the oldest waiting request). A thread asked about its project's commands is at no step yet, so its row has none. The engine gives codes and names; the UI writes the sentence. It is read only while the screen is open
  (`IWorkspaceService.ObserveAllThreadsAsync`): a reset, then changes. No message, command, path or tool input is in it.
- **AC-12. The screen** (`WsAll`, point 12).
  - The header, the four filters, New thread, the groups in order with empty ones hidden, and the footer with the real cap.
  - The row's mark, title, project, sentence and button. The button does its one thing; anywhere else on the row opens the thread. Retry and
    Start now stay on All threads; Review and Open open the thread.
  - Enter opens the focused row; every row and button has an accessible name that includes the thread's title.
  - Rows are drawn through `VirtualList`: 500 threads make no more row views than fit, by count.
  - `WsAll`'s geometry within 1 px in three themes, and a guard at 960 by 640 (`WsAllMinimum`) and for a filter with nothing in it.
- **AC-13. A queued thread's own view** shows that it is queued, why it waits, and Start now. `ComposerState.QueueBlock` carries what its row's
  `QueueBlock` does, and is sent to an open view when the hold begins, changes or ends.
- **AC-14. Notifications** (points 13 and 15).
  - `IUserNotifier` takes a kind (`NeedsYou`, `Finished`, `Failed`) and the title, or null. Each is sent once, after the store holds the state,
    and not while the window has focus or the setting is off.
  - A title is passed only when `title_source` is `named`. A thread with its first-line title sends "Saffron" and the sentence: a test puts
    a canary in the first line, fails the title call, and finds the canary in no notification.
  - A workflow of three steps sends one `Finished`. A pause, a quit and a deletion send none.
  - Withdrawn on answer, a new run, opening the thread, and deletion. Issue #46 is a flaky test in this path: a notification sent while its
    thread is deleted must still be withdrawn, and its fix belongs here.
  - Log 2200 gains the kind, never the title.
- **AC-15. Clicking one** (point 14). `app.open-thread` with a thread's id presents the window and selects the thread. An unknown id, an empty string
  or a deleted thread's id presents the window and changes no selection. The unsaved-changes question of Agents and skills still comes first.
- **AC-16. Settings, General.** "Threads running at once" with its − and + (disabled at 1 and 10), and "Send a notification", as the frame draws
  them, keyboard and names included. The rows not built are not drawn.
- **AC-17. Log lines.** Queued, begun (by loop or by Start now), held (the block's code), and cap changed. Thread ids, codes and counts only. Ids
  1292 to 1297, and 1300 for a look at the held queue that threw (its type only).

- **AC-18. Paused after reopening** (point 8, as the owner changed it; the parts after the first are Claude's reading).
  - Threads that were `queued` when Saffron last closed do not begin at launch, whether it was quit or killed. They stay `queued`, keep their
    order, and are paused: `SendBlock.PausedSinceReopened` in their row's and their view's `QueueBlock`. It is a reason of its own, apart
    from a worktree thread passed over.
  - `IThreadService.ResumeQueueAsync` lets them all go: they begin oldest first, under the cap, through AC-4's checks. A second Resume, one
    while a pass runs, and one after the engine stopped each do no harm. A quit during it leaves each thread `queued` or stopped by the quit.
  - Start now begins one and leaves the rest paused.
  - A thread started in this run works or queues past the paused ones. A freed slot, a raised cap, a new thread, the provider's settings, git
    coming back and the window's focus each leave them paused.
  - Nothing is stored: opened a second time without Resume, they are paused again.
  - Deleting the last paused thread ends the pause.
  - Before Resume, paused threads alone cause no provider check, no keychain read and no notification.
  - All threads: a paused row says "Paused when Saffron closed" and keeps Start now. The Queued heading has Resume on its line, named "Resume
    queued threads", while any thread is paused. It works by keyboard, and takes no pointer press for 400 ms after it comes or moves.
  - The thread's own view: "This thread is paused. It was queued when Saffron closed.", with Start now and Resume queue.
  - `WsAll` does not move. `AllThreadsPaused` and `ThreadPaused`, and each at 960 by 640, are guards in three themes.

## Tests

Write each test first, see it fail, then build. Tests wait on signals, never on time (ADR 0056). New `EngineSignals`: `QueuePassEnded` (one pass
of the loop is over, whatever it did; called last) and `BeforeSlotClaim` (a start is about to claim; the engine waits for the task). At the merge of A and C: `BeforeNotification`.

- **Engine**, on a real SQLite file and the fake provider, whose turns end when the test says: AC-1 to AC-11, AC-14 with a recording notifier.
- **`RunSlots` alone:** claims, releases, order, a cap raised and lowered, and many concurrent claims never passing the cap.
- **Migration 0016:** an existing thread reads as `first_line`; `SetThreadTitle` makes it `named`; the selection setting is gone.
- **UI:** the rows' sentences and buttons, filters, order, the empty states, the selection, Settings, the form's line.
- **Platform.Linux:** the notification built for each kind, with and without a title; the action's target checks.
- **Live, by hand** (`check-live.sh`, a new S5d launch): two threads run while a third waits, then starts; Start now; quit and reopen with one
  queued, which begins only once Resume is pressed. A notification clicked on the owner's desktop is theirs to try: the private bus has no notification server.

## Streams

Each goes through `create-feature`: the developer, then the reviewer, then infosec (A and C at least).

| Stream | Scope | Depends on |
|---|---|---|
| **A, engine** | First commit: the Contracts types (`AllThreadsSelected`, `AllThreadsRow`, `ObserveAllThreadsAsync`, `StartNowAsync`, `SendBlock.Queued`, `IRunSettings`, `NewThreadState`'s flag) with fixtures, and migration 0016. Then AC-1 to AC-11 and AC-17 | — |
| **B, UI** | AC-9's line, AC-12, AC-13, AC-16, the rail, the fidelity frames; the Linux head's composition of `IRunSettings` | A's first commit |
| **C, notifications** | AC-14 and AC-15: `IUserNotifier`, the engine's sends and withdrawals (`ThreadEngine.Gates.cs`, `.Permissions.cs`, the end of a turn), `GioNotifications`, the GTK action | A's first commit |

B runs beside A and C, on fixtures. A and C both edit `ThreadEngine.cs` where a turn ends (`FinishAsync`): C merges after A.

## As built: stream A, the engine (2026-12-22)

- **The queue's loop and Start now begin a thread the same way** (`ThreadEngine.Queue.cs`), and the project-commands card shares the step that
  begins a held thread. Whatever a begin throws before the store holds it, the thread is queued again, with no slot.
- **What the review changed is in ADR 0077**, marked as added: a thread whose check in a worktree cannot be made is passed over (points 2 and
  7), the engine looks again for a keychain unlocked elsewhere (point 7), and Start now refuses a project folder that is gone but fails a
  worktree that is (point 9).
- **What threads were passed over for lasts as long as one of them waits**: after that the next worktree thread is checked for itself.
- **A failure that the store refuses** leaves the thread queued and is not tried again until the next wake.
- **`AllThreadsRow.Asks` and `ComposerState.QueueBlock`** were added for stream B: codes only. An open queued thread is told of its block when only that changes.
- **A setting left over from before** (`workspace.selection`) is deleted at the start as well as by the migration.

## As built: stream B, the screens (2026-12-22)

Built on the fakes, then joined to the engine: see [the join](#as-built-the-join-2026-12-22). The Linux head composes `SaffronEngine.RunSettings`.

- **The way back is in one place:** `ShellViewModel.PressRail`. The screen lives as long as the window, so its filter is kept; it reads the
  engine's rows only while it is shown.
- **The groups are lines of one `VirtualList`,** which now can be told each row's height (`RowHeight`), so there is no box per group to
  compare with the frame's `section`s. A list read from its top stays there when a row comes in first.
- **Filters:** Needs you holds the failed and stopped threads too, as its group does. Queued shows only under All, which has no filter of its own.
- **Start now that finds the thread already begun is not a refusal.** A refused Retry or Start now is said in the row's sentence until the
  thread changes, All threads is shown again, or the provider's card has shown the cause and shows it gone, and to a screen reader. A Retry of a thread already working is not one
  either, and a refusal that arrives after the row changed is dropped.
- **A pointer press on Retry or Start now is refused for 400 ms** after its row is put in the list or changes its place in it, by feature 0027's guard, so a double click
  cannot act on the thread that moved into place. The keyboard, Review and Open are not held back. Start now in the thread's own view has the
  same guard from when it appears, as the first click of a double click on the row opens that view under the pointer.
- **Focus follows a thread that moves** to the same button of its row; if the thread left, to the Open button of the row now nearest, never its
  Retry, so a second Enter starts nothing. It stays where it is if the user moved it, or left the screen, before it could follow.
- **Nothing is read, and no row is worked on, while another screen or destination is open.** Changes that come together move lines in runs.
- **Differs from `WsAll`:** a Done row says "Finished" where the frame says "Sent" (the row has no such fact); the side panel draws no
  project as the open one; `Open folder` is drawn, as everywhere.
- **Differs from `SettingsGeneral`:** only the two rows of AC-16 are drawn, so they sit higher than in the frame.
- **What the geometry check allows:**
  - `WsAll`: no group box is compared; the side panel's two marks by y and size only (this frame draws them 2 px left of `WsNew` and
    `ThreadSingle`, which the panel is built to); the title and the filter in the header as wide as their words (`textSized`, DQ-111).
  - `SettingsGeneral`: the two headings by x, width and height, not y; Fewer, More and the switch by y from "When a thread needs you".
  - `ThreadQueued`: no composer or transcript height, and Start now's y from the input (issue #7).
  - `WsAllMinimum`, `AllThreadsEmpty` and `ThreadQueued` are guards measured from the app: they hold what was built, not a frame.

Provisional sentences, all in `AllThreadsSentences`, `RunSentences` and `GeneralSettingsViewModel`:

| Question | Sentences |
|---|---|
| DQ-260, waiting | "The agent wants to run a command", "wants to edit a file" or "needs your approval"; "The project's commands wait for you"; "Waiting for your sign-off"; "... has a question for you"; "the loop stopped and asks you"; "Waiting for you" |
| DQ-260, the rest | "Working"; "paused"; "stopped"; "stopped, ..." for each failure; "Finished"; "That didn't start. Open the thread to see why." |
| DQ-260, a queue that is held | "Waits: ..." with: add your token in Settings; the provider didn't accept it; the keychain can't be reached, or is locked; the CLI isn't installed, hasn't been checked, or can't be checked yet (the check in a worktree: git may be gone); the project's folder is missing; Saffron can't start it yet |
| DQ-262 | "Nothing needs you."; "No thread is working."; "No thread is done yet."; "No threads yet." |
| DQ-264 | "Queued" in the header; "This thread is queued. It starts when a running thread finishes." above the composer, Start now beside it; when the queue is held, the second sentence is All threads' own, as in "This thread is queued. Waits: your keychain is locked.", with Open Providers where that helps |
| DQ-265 | "Waits in Queued until a running thread finishes."; "Waits in Queued behind the threads before it." |
| DQ-267 | "Couldn't read these settings."; "Couldn't save the change."; the footer's "Settings, General" is text, not a link |

## As built: stream C, notifications (2026-12-22)

- **One slot a thread.** `ThreadEngine.Notifications.cs` reserves a thread's notification under its lock where the state changes, and sends it
  once the store holds the state. Notifications are numbered in the order they were reserved, and `NotificationSlots`, which the desktop's
  notifier and the tests' fake share, refuses one that comes after a later one of the thread's or after its own withdrawal.
  Two commands waiting at once show one notification, which goes when the last is answered.
- **A gate's, a loop's or a publish step's answer that ends the workflow** also sends Finished or Failed: the thread came to that state.
- **Issue #46 was the test's race, not the question path's.** The first question's own send can withdraw it a second time, late; the test took
  that for the delete's withdrawal. It waits for the right id, and with the numbers no second withdrawal is needed. The approval path
  never looked again after sending, which was a race of the product's own; the same rule closes it.
- **Notifications of an earlier run** are withdrawn when their thread is next opened, run or deleted. The desktop knows a notification by its
  thread's id, so a new one takes the old one's place. Whether it honours a withdrawal by a later process is up to the desktop.
- **A quit sends none**, even for a thread that ends Failed because it was waiting, and takes down every notification still up: as GTK's main
  loop ends, or from the engine's stop when a signal ends the app (which waits at most a second for it). A crash or a kill leaves them up.
- **A second request the store refuses** leaves the first one's notification up while the first still waits.
- **A title that repeats the first line**, whole or any start of it, is not a name: the thread stays `first_line` and keeps its first-line
  title. Both are cleaned the same way and compared without case; the line is not shortened first, so a line of any length is caught. **The
  cost:** a good short name that happens to begin the line ("Fix the login redirect" for "Fix the login redirect when the session has
  expired") is refused too, since nothing tells the two apart. This is the private side.
- **Turning the switch off** takes down what is up, once the store holds the change (`RunSettingsService.NotificationsTurnedOff`).
- **An opening through `app.open-thread` holds the commit message's and the pull request's drafts**, of whatever thread the window then shows, until a key or a pointer button is pressed
  in the window, one of the panel's commands or its button runs, or a thread is picked in the window, as from an accessibility tool (`UserInput`, `CommitViewModel.HoldDrafts`). The quiet merge check for a watched pull request still runs, as on any selection.
- **Log 2200 says `send_queued` or `withdraw_queued`**: the desktop is asked later, on the main loop, always in the order asked. A try at an
  earlier run's notification is not logged, as nothing says there was one.
- **`app.open-thread` changes nothing under a dialog**, one more guard than AC-15 asks for: the window is presented and the dialog stays.
- **A notification that cannot be sent never fails the thread:** log 1298, with the type of the failure only.
- **The switch** is read from the run settings in memory before each notification; one that could not be read at the start is off.
- **A queued thread that fails** (its folder is gone, or its message cannot be read), by the loop or by Start now, sends Failed once; none
  when the store refuses the failure. Waiting and beginning send nothing, and a begin withdraws what an earlier run left up.
- **A quit** ends the queue's loop first and closes the notifier next, also when the wait for the loop is given up.
- **The window gaining focus** makes the queue's quiet look (AC-4): `Gtk4WindowChrome.FocusGained`, joined to the engine in `Gtk4Shell`.
- **Left as is:** a thread already open, with the window behind another, keeps its notification until it is answered, run or opened again.

- **Every row and header draws a title, and every row a project's name, with hidden characters as U+FFFD** (`ThreadTitles.Shown`), and a
  first-line title is stored that way. The new-thread form and a thread's header draw the project's name and path the same way. The worktree's branch is unchanged: its slug keeps letters and digits only.

## As built: paused after reopening (2026-12-22)

- **`RunSlots` keeps the pause:** `PauseQueued` marks what is queued as the engine loads, `Resume` clears the marks, and `First` and `Claim`
  pass a paused thread over. The mark stays when Start now takes a thread out of the queue, so one put back after a refused write is paused still.
- **Resume tells every open view and All threads at once,** so a thread that still waits for a slot says that instead.
- **Resume goes on the engine's answer, not on the press:** the button goes when the rows say nothing is paused. Focus on it then goes to
  the first queued row's own button, which opens the thread, so a second Enter starts nothing.
- **The heading is as high as the button while it has one.** As that moves the rows below, they take no pointer press on Start now for 400 ms.
- **Log lines** 1301 (how many are paused) and 1302 (resumed).
- **`AllThreadsPaused` and `ThreadPaused`** and their `Minimum`s are guards measured from the app. Taken again when DQ-269 was answered (feature 0047, round F).

## As built: quitting while a thread is read (2026-12-22, code review)

- **The store refuses reads once it is closing, and waits up to 2 s for those in flight** before it closes its last connection. A read that
  outlived it left `saffron.db-wal` and `-shm` behind, which failed a joined test's clean-up now and then. A read that never ends is given up on, with log 3017.
- **A read refused at a quit is cancelled, not failed:** the older pages of a conversation and of Events stay as they were, and a Start now
  that a quit overtakes leaves its thread queued. The Linux head stops the engine after the window's main loop has ended, so nothing is drawn by then.

## As built: the join (2026-12-22)

- **The real engine and the real view models are tested together** (`tests/Saffron.Engine.Tests/Integrated/ManyThreadsTests.cs`), composed as the
  Linux head composes them, with no view: what Saffron opens on, a third thread that waits and then starts, Start now from the row and from
  the thread, a locked keychain, the cap changed in Settings, a notification clicked from All threads, a queued thread or Settings, and a
  quit with one queued, resumed from its heading and from its own view. That test project now references `Saffron.UI`.
- **The fakes now answer as the engine does:** an unlisted thread is not selected; when the open thread goes, All threads is shown; a thread
  leaves the waiting list, and its row what it asked for and what held it, once its state changes; Retry of a thread that has not failed says it is
  busy. The fakes still never queue a new thread: a fixture says which thread is queued.
- **`S5d` in `check-live.sh`** is `PHASES="many reopen"`, on request. It has not been run: it needs the CLI signed in.
- **Owed by hand: the window's focus wakes the queue.** No test holds the line that joins them (`Gtk4Shell`, `chrome.FocusGained` to
  `LookAgainForQueueAsync`); the engine's side is tested. On a real desktop: with two threads working and
  one queued, lock the keyring and pause one of the two, so that the queued row says it waits for the keychain; unlock the keyring in
  another program and return to Saffron. The thread begins with no press and no prompt.

## Designer questions

For the designer's note, DQ-260 to DQ-269. Answered 2026-12-27: [feature 0047](0047-the-2026-12-27-design-answers.md), round F, says what changed.
- DQ-260: the sentence on each All threads row, for every state and reason `WsAll` does not show, and for a queue the provider blocks.
- DQ-261: stopped threads sit under Needs you, with Open. Is that right for one the user stopped on purpose?
- DQ-262: All threads with nothing in a filter; and that the new-thread form opens when there are no threads at all.
- DQ-263: the way back to All threads (kept for now by the owner, below).
- DQ-264: a queued thread's own view: its sentence, where Start now sits, and the composer's refusal.
- DQ-265: the form's line when the thread will queue.
- DQ-266: the notification's sentences: "Needs you", "Finished", "Failed".
- DQ-267: Settings, General with only two rows; and whether "Settings, General" in `WsAll`'s footer is a link.
- DQ-268: what the empty message box says while a draft is held: a thread opened from its notification with the Changes panel open asks for
  no draft until the user acts in the window. Today the box is empty and nothing says why.
- DQ-269: threads that were queued when Saffron closed are paused when it opens. All threads: "Paused when Saffron closed" on the row, and
  Resume at the right of the Queued heading, which makes the heading higher. The thread's own view: "This thread is paused. It was queued when
  Saffron closed.", with Start now and Resume queue. Are the words, the place and a button in a heading right? `WsAll` draws none.

## Open questions

- **How do you get back to All threads?** Answered by the owner, 2026-12-22: "thats fine for now". No frame says. Built: press Workspace in the rail while
  already in the Workspace. The alternative is a row at the top of the side panel, which is easier to find but changes every frame that draws
  the panel. It blocks nothing.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | The thread's short title goes to the desktop's notification service |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | Anyone who can see the lock screen or the desktop's notification history can read a thread's title and state |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | The desktop may keep a notification's title in its history until Saffron withdraws it |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The notification service is on this machine; queued threads make the same provider calls, later |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | All threads shows what each thread already holds |

**Result:** PIA: [docs/privacy/0006-thread-titles-in-notifications.md](../privacy/0006-thread-titles-in-notifications.md)

## Risk

No new entry is proposed; infosec decides. For its review:
- **`app.open-thread` can be activated by any program on the session bus.** It only presents the window and selects a thread (AC-15).
  Selecting can ask GitHub about a watched merge; drafts wait for the user (ADR 0077 point 14). R-089, accepted.
- **Agents begin as slots free, with no press.** None begins at launch: those of an earlier run wait for Resume (AC-18). The cap limits how many work at once, so the whole queue
  can begin in turn with nobody present. They have a new thread's permissions and stop at the same cards; edits in the thread's folder ask
  for none, and for a My checkout thread that is the user's own working tree. R-090, accepted.
- **A title on the lock screen.** The owner accepted title and state (ADR 0063 point 7); first-line titles are kept out (AC-14).
