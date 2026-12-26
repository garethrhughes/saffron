# Delta 2026-12-27: many threads

The sixth round over the questions open on 2026-12-27: DQ-260 to DQ-269 (feature 0037). **As built** means the build's words and look stand;
**Change** says what is different. Where an answer's text and a frame disagree, **the frame wins**.

Frames, on the canvas page **Answers 2026-12-27: many threads**:

| Frame | What it is |
|---|---|
| `ManyThreads.dc.html` | Rows, the queue, notifications, the held draft (answer sheet) |
| `WsAll.dc.html`, `SettingsGeneral.dc.html` | Corrected, see DQ-267. They wait in `queued/round-f/` with their references |

## What the build has to change

1. **A thread the user stopped goes to Done**, with a square and "Stopped by you" (DQ-261).
2. **Resume is a link**, and the Queued heading is 20 high with it and without it (DQ-269).
3. **"Settings, General"** in the footer is a link (DQ-267).
4. **The group is called Notifications**, and its line says all three cases (DQ-267).
5. **A held draft says so**, with Draft a message (DQ-268).

## Answers

- **DQ-260. As built**, all the sentences, those of a held queue included.
- **DQ-261. Change.** Needs you is for what waits on the user. A thread the user stopped waits on nothing, so it goes to Done: a hollow square of
  8 px in `text-secondary`, "Stopped by you" ("Step 1 · stopped by you"), and Open. It isn't counted in "needs you" in the top bar. A
  thread that failed, one that Saffron stopped, and one the user paused stay in Needs you.
- **DQ-262. As built**, the four sentences, 12 px in from where the rows begin. With no threads at all the new-thread form opens, as built.
- **DQ-263. As built.** The owner's word on 2026-12-22: fine for now.
- **DQ-264. As built**: the header, the sentence over the composer with Start now, Open Providers where it helps, and the refusal.
- **DQ-265. As built**, both lines.
- **DQ-266. As built.** The title and the state, nothing more, as the owner decided (ADR 0063, point 7).
- **DQ-267. Change.** The heading is "Notifications". The line: "When a thread needs you, finishes or fails, while Saffron's window isn't focused.
  It never includes what the agent said." "Settings, General" in the footer of All threads is a link to that page. Two rows are enough
  until the rest of the page is built.
- **DQ-268. Change.** Under the empty box: "Not drafted yet." and the link Draft a message, which starts it. Anything else the user does in the
  window starts it too, as built. A draft still isn't asked for by a notification alone.
- **DQ-269. As built**, the words, the place, and Start now and Resume queue in the thread's own view. **Change:** Resume in the heading is a link of 12 px,
  not a button, so the rows don't move when it comes and goes. Its accessible name stays "Resume queued threads".
