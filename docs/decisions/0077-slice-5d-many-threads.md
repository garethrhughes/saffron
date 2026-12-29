# 0077. Slice 5d: the running cap, the queue, All threads, and notifications

**Status:** Accepted. The owner (Gareth Hughes) answered 5d's two questions on 2026-12-22:
- "Run at once", for a message or Retry on an existing thread at rest while the cap is full (point 3);
- "Start by themselves", for threads still queued when Saffron was quit. **Replaced by the owner the same day:** "Lets change my previous
  answer, if I re-open the app it pauses until I resume" (point 8).

The rest builds on settled records (0011, 0063 row 5d and point 7, the `WsAll` and `SettingsGeneral` frames) or is accepted on
record ([0042](0042-what-comes-to-the-owner.md)). Point 11's way back to All threads was kept by the owner, 2026-12-22 ("thats fine for now").
Built 2026-12-22 (feature 0037).
**Amends:**
- [0011](0011-thread-model.md): only a new thread queues. A thread that has begun never waits for a slot, so the cap can be passed.
- Feature 0001, decision A-16: Saffron opens on All threads, not on the last thread (as [0063](0063-slice-5-in-four-parts.md) row 5d
  already says).
- Feature 0003, O-7 and DQ-40: a notification may carry the thread's title and state (0063 point 7), with point 13's limit.

**Builds on:** [0034's card](0074-project-commands-with-no-wiring.md) (a thread held before its first step),
[0070](0070-a-small-model-names-each-thread.md) (short titles), [0056](0056-tests-wait-on-definite-signals.md) (tests wait on signals).
**Brief:** [feature 0037](../features/0037-slice-5d-many-threads.md). **PIA:** [0006](../privacy/0006-thread-titles-in-notifications.md).

## Context

Today every start runs at once. `ThreadState.Queued` exists in the enum, the database's CHECK and a few guards, but nothing enters
it. A working thread is one whose `State` is `Working`, and that state is written in about a dozen places. Saffron opens on the last
thread; there is no screen that shows them all. A notification says only "An agent is waiting for you.", is sent only when a thread
needs the user, and clicking it does nothing: `app.open-thread` was never registered.

## Decision

### The cap and the queue

1. **The cap counts threads whose state is `working`.** `needs_you` holds no slot (0011), nor does any thread at rest. A title call
   and a commit-message draft are not threads and are not counted. The default is 2.
2. **A new thread takes a slot or waits in `queued`.** It takes one only when a slot is free and nothing is already queued, so a new
   thread never passes an older one. The order is the thread's `created_at`, then its id. *Amended 2026-12-22 (the review of stream A):*
   a thread passed over (point 7) is not waited for. A new thread takes a free slot past it, and it keeps its place.
3. **Everything else runs at once, even over the cap** (owner, "Run at once"): a message, Retry, Run it again, and any answer (an
   approval, a gate, rounds, a publish step). While the count is at or over the cap, nothing leaves the queue.
4. **The project-commands card comes before the queue** (0074 point 7). A thread that asks starts in `needs_you` and takes no slot. Its
   answer begins the first step at once, as 0011 says of every answered thread. It does not join the queue.
5. **One place decides who has a slot.** A new `RunSlots` in Core, with its own lock, holds the set of threads working and the queue.
   - `Claim(thread)` decides in one step: a slot, or a place in the queue. It is called before the thread is written, because a thread
     is in the catalog only after its write; counting the catalog would let two starts both see the last free slot.
   - A slot follows the state. The setter of `ThreadEntry.State` tells `RunSlots`, so every present and later writer of the state,
     an undo after a refused write included, takes or frees the slot without a call of its own to forget.
   - Its lock is a leaf: nothing else is locked while it is held.
6. **A queued thread has begun nothing.** The start follows `HoldForCommands`: one flushed write holds the thread, its copies, its
   workspace, the user's message, `draft` to `queued`, and the walk to its first step. No `step_started`, no turn, no
   provider call for the thread's work. The worktree is made at the start, so the base is the one shown when the user pressed Start. The
   title call runs at the start, as today.
7. **One loop starts queued threads.** It wakes when a slot is freed, the cap is raised, a thread is queued, the engine becomes ready, the queue is
   resumed (point 8), or the provider's block changes. Each pass claims for the oldest, checks the provider and the folder as `ContinueAsync` does, and
   begins the step at the cursor with `queued` to `working` and `step_started` in one write.
   - **The provider is blocked** (signed out, a locked keyring, an untrusted CLI): every queued thread would meet the same block, so the
     queue holds. The threads stay `queued`, and the row says what it waits for. Nothing fails.
     *Added 2026-12-22 (the review of stream A):* a keyring unlocked outside Saffron tells Saffron nothing, so while the provider holds
     the queue the head has the engine look again, once and without a prompt, each time the window gains focus.
   - **The check in a worktree cannot be made** (`IsolationNotChecked`: git is gone). *Added 2026-12-22 (the review of stream A):* only a
     thread whose next step is an agent's in a worktree needs that check, so it does not hold the queue. Each such thread is passed over
     and those behind it begin. It stays `queued` in its place, its row says why, and it is tried again when git or the provider's
     settings change, and once more after any pass a freed slot, a new thread or a raised cap asks for. One check answers for them all.
   - **The thread's own folder is blocked** (the project moved; the worktree is gone, or a link or another folder is in its place):
     that thread becomes `failed` with
     `WorkspaceMissing`, and the next one is tried.
   - **The write is refused, or anything throws before it is stored:** the thread stays `queued`, with no slot, and is tried at the next
     wake, not in a tight loop. That holds for the write of a failure too.
8. **After a restart, queued threads are paused until the user resumes them** (owner, 2026-12-22: "Lets change my previous answer, if I
   re-open the app it pauses until I resume"). This replaces "Start by themselves". A quit leaves queued threads as they are, and at the
   next launch none of them begins: they stay `queued`, in their order, and paused. The rest of this point is Claude's reading of the
   answer, on record and not the owner's words:
   - **One Resume lets them all go.** They then begin oldest first under the cap, through every check of point 7. It can be pressed
     twice, or while a pass runs, and does nothing once Saffron is closing.
   - **Start now** on one begins that one alone; the others stay paused.
   - **A thread started in this run is not paused.** It runs or queues as before. Paused threads are passed over, with their places kept
     and no slot used, and nothing but Resume lets them go: not a freed slot, the cap, the provider, git, or the window's focus.
   - **Nothing new is stored.** The pause is what is `queued` as the engine loads, so closing without resuming pauses them again, and a
     crash does the same. A paused thread that Start now could not begin is still paused.
   - **Deleting the last paused thread** ends the pause, and its Resume goes.
   - **Paused threads alone ask for nothing:** no notification, no provider check and no keychain read before Resume.
9. **Start now** begins one queued thread, over the cap if need be, once. The cap does not change. A start by the loop and by Start now
   meet under the thread's lock, and only one of them begins it. A blocked provider refuses, with the composer's own reason. *Amended 2026-12-22 (the review of
   stream A):* a project folder that is gone refuses too, and the thread stays `queued`, since the user can put it back; a worktree that
   is gone, or a first message that cannot be read, fails the thread as the loop does.
10. **A queued thread takes no message and cannot be paused.** The composer refuses with a new block, `Queued`. The ways out are Start now,
    its turn coming, and Delete, which removes it like any thread at rest (`WsStates`). A stop would leave an agent thread at rest whose
    first message was never sent.

### All threads

11. **All threads is a selection of its own** (`AllThreadsSelected`). Saffron opens on it, and it is what a deleted selection becomes. With
    no threads at all, the new-thread form opens instead, as now. The remembered selection (`workspace.selection`) is no longer
    written or read, and is removed. *Kept by the owner for now, with the designer as DQ-263:* pressing Workspace in the rail while already in the Workspace goes to
    All threads; from another destination it returns to what was open. The top bar's pill still opens the next waiting thread (item 19).
12. **The groups are Needs you, Working, Queued, Done**, in that order, an empty one hidden (`WsAll`).

    | Group | States | Order | Button |
    |---|---|---|---|
    | Needs you | `needs_you`, then `failed` and `stopped` ("Shown like failed", `WsStates`) | waiting longest first, then latest first | Review; Retry when the failure can be retried; otherwise Open |
    | Working | `working` | latest first | Open |
    | Queued | `queued` | oldest first | Start now |
    | Done | `done` | latest first | Open |

    The pill still counts `needs_you` only.

    *Amended 2026-12-27 (the designer's DQ-261, [feature 0047](../features/0047-the-2026-12-27-design-answers.md), round F):* a thread the user stopped is
    under Done, with Open. One that Saffron stopped, that the user paused or that failed stays under Needs you. Who stopped it is read from its events; nothing new is stored.

### Notifications

13. **A notification is sent when a thread comes to need the user, finishes, or fails**, while the window is not focused. Its title is
    the thread's title, and its body is one fixed sentence for the state. A workflow sends one at its end, not one per step.
    `stopped` and `queued` send none.
    - **Amended 2026-12-28** (Gareth Hughes, "yes"; DQ-438; built with round H of [feature 0047](../features/0047-the-2026-12-27-design-answers.md), not before):
      a thread that Saffron itself stopped sends one too, "Needs you", as it waits under Needs you and nothing else says so while the
      window is out of sight. A thread that the user paused or stopped, and a queued one, still send none. The rule on titles below holds for it.
      *As built, 2026-12-29:* there are two such stops, a next step that can't start after a handoff and after a publish step. None is sent at opening for a thread stopped in an earlier run. Gareth Hughes accepted the addition to PIA 0006 on 2026-12-29 ("Yes to all").
    - **A title that is still the task's first line is never sent.** Until the small model has named the thread (or if it never does),
      the notification says "Saffron" and the sentence only. The first line is task text, which 0063 point 7 forbids. This is stricter
      than what the owner accepted, so it is on record. A model's answer that is the first line, or any start of it, counts as the first line. A new column, `thread.title_source`, says which title it is; existing threads
      count as first-line, because nothing recorded otherwise.
14. **Clicking a notification opens its thread.** The Linux head registers `open-thread`, taking a string, beside
    `Gtk4SingleInstance`'s present action. Any program on the user's session bus can activate it, so it does one thing only: present the
    window and select the thread with that id. An id that is not a thread's is ignored. It never starts or answers anything.
    - *As built (infosec over stream C, L-3):* selecting a thread does more than show it. It withdraws the thread's notification; for a
      thread whose merge is being watched it asks GitHub, quietly, whether the pull request merged, as any selection does; and with the
      Changes panel left open it would send the diff to the model for a commit message or a pull request's text. After an opening through
      this action those drafts wait until the user presses a key or a pointer button in the window, or uses the panel.
15. **A thread's notification is withdrawn** when it is answered, runs again, is opened, or is deleted. *As built:* also when the switch is
    turned off, and every one still up when Saffron closes, because the desktop may not let a later run withdraw it.

### Settings

16. **The cap is `threads.running_cap`** in the user's settings: 1 to 10, default 2, and 2 when missing or unreadable. It is edited in
    Settings, General ("Threads running at once", `SettingsGeneral`). Raising it starts queued threads at once; lowering it stops nothing.
    General also gets "Send a notification" (`notifications.enabled`, on at first). Its other rows are not drawn until they are built.

## Consequences

- Slice 5's exit, second half: two threads run while a third waits.
- No agent begins as Saffron opens: threads queued in an earlier run wait for a press (point 8). During a run an agent can still begin
  working, and using tokens, as a slot frees, with no press at that moment. The cap limits how
  many work at once: as each finishes, fails or stops at a card the next begins, so the whole queue can run in turn with nobody present.
  Those runs have only the permissions any new thread has, and stop at the same cards; reading and editing files in the thread's folder
  asks for no card, and for a My checkout thread that folder is the user's own working tree (R-090).
- The cap limits what starts, not what runs: several answered threads can work at once.
- A queued worktree thread works from the base as it was when Start was pressed.
- A thread's short title can show on a lock screen (PIA 0006). The switch in point 16 turns that off.

## Alternatives considered

- **Counting working threads in the catalog at each start:** two starts at once would both pass (point 5).
- **A full turn that waits for its slot before running:** its `step_started` would already be written, so a restart would read it as cut off
  and fail it. Holding before anything begins needs no recovery.
- **Failing queued threads when the provider is blocked:** a keyring still locked at launch would fail the whole queue.
- **Queued threads starting by themselves after a restart:** the owner's first answer, replaced (point 8).
- **Storing the pause:** it would have to be cleared on every way out of the queue, and tells nothing that `queued` at load does not.
- **Queueing messages and Retry too:** offered to the owner, who chose "Run at once".
