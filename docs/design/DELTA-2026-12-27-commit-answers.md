# Delta 2026-12-27: committing, pushing and pull requests

The second round over the questions open on 2026-12-27: DQ-200 to DQ-206, DQ-210 to DQ-225, DQ-240, DQ-243 to DQ-259,
DQ-271, DQ-277 to DQ-280, DQ-285 and DQ-288 (features 0020, 0035 and 0036). **As built** means the build's words and look
stand; **Change** says what is different. Where an answer's text and a frame disagree, **the frame wins**, except for the
texts under "Words that need a second look".

Frames, on the canvas page **Answers 2026-12-27: commit and pull requests** and in this folder:

| Frame | What it is |
|---|---|
| `CommitPanel.dc.html` | The panel in six states, and the checks and merge lines (answer sheet) |
| `CommitMessages.dc.html` | Refusals, the review rule, the questions, the token dialog, the transcript rows (answer sheet) |
| `WsDone.dc.html` | Corrected, see DQ-221 and DQ-249. A screen, so its geometry is a spec |

## What the build has to change

1. **A long refusal has three parts**: what happened, what to do, and a folded Why (DQ-277 to DQ-279, DQ-285).
2. **Commit without hooks** and **Push without hooks**, for one commit or push, when the hooks changed (DQ-277, issue #72).
3. **The review rule is edited in rows**, not in one text box, and also in Settings › Projects (DQ-200, DQ-218).
4. **Add it / Don't add** for a repository's suggestion (DQ-201).
5. **The waiting strip names who is waited for** (DQ-202, DQ-211).
6. **Shorter warnings** over the footer (DQ-215, DQ-240, DQ-258).
7. **The pull request's fields hang under its switch**, behind a rule, with Open as a draft last (DQ-250, DQ-251).
8. **A switch that can't be used isn't drawn**; its name and reason stay (DQ-204, DQ-216, DQ-244, DQ-249).
9. **What was done is a list** once everything is committed (DQ-205, DQ-210).
10. **Finish without publishing and Stop** have a strip of their own (DQ-248).
11. **The token's permissions are a list** (DQ-253).
12. **Read them again**, a button, when the changes couldn't be read after a commit (DQ-288).
13. **The workflow strip is 46 high**, everywhere (DQ-221).

## Words that need a second look

These keep the build's facts in a shorter form. Have infosec confirm them before they are built; until then the built words
stand.

- The warnings for hooks, `.gitattributes`, `commands.yml` and GitHub Actions files (DQ-215, DQ-240, DQ-258).
- The refusals and worktree sentences in three parts (DQ-277 to DQ-279, DQ-285).
- Commit without hooks and Push without hooks. They run less than Run my hooks does, but a hook may be the user's own check,
  for example for secrets. That is why the row says so in `warn`.
- The line under a project's own agent in the review rule (DQ-218).

## The review rule

- **DQ-200. Change.** Both places. In Settings › Projects, each project's card gets a Review rule row under New threads in:
  the reviewers' names, and Change. The Commit panel keeps its Change. Both open the same editor.
- **DQ-201. Change.** An info line, "This repository suggests adding **infosec** to the review rule.", its condition in Geist
  Mono, then **Add it** (raised) and **Don't add** (ghost). It stands in the panel and in the project's card, under the rule.
  After Don't add it isn't offered again until the repository suggests something else. A suggestion that can't be read keeps
  the built sentence and has no buttons.
- **DQ-218. Change.** One row for each reviewer: the agent (a list with the agent chip's headings), what counts as passing (a
  Geist Mono field), and ×. "Add a reviewer" at the left, Cancel and Save at the right. No `project ` prefix: a project's own
  agent has "· project" in `warn`, and one line under the rows says what that means. A condition that can't be read is said
  under its own row in `danger`, and Save stays off. The conditions in the frame are examples.

## The panel

- **DQ-202, DQ-211. Change.** The strip over the footer has the working dot and names who is waited for: "Waiting for infosec
  to pass these changes."; two: "Waiting for reviewer and infosec to pass these changes." The reviewer lines are as built.
- **DQ-203, DQ-213. As built**, a ghost button left of Commit, shown only while the rule isn't met. The dialog's sentence is
  shorter and adds a fact that was missing: "They aren't pushed." The line about who runs git makes room for the button.
- **DQ-204, DQ-216. Change.** The three switches work now on Linux. Where a head can't do one yet, its name and "Comes in a
  later update" stand at full strength, with no switch.
- **DQ-205, DQ-210. Change.** With everything committed the panel says "Nothing left to commit." and lists what was done
  under "This branch": committed, pushed, the pull request, oldest first. When the thread changes something again, the files,
  the message with a new draft, and Commit come back above that list. The header's button, the panel in the diff's place, the
  8 rows, "and N more files" and the reasons a thread offers no commit: as built.
- **DQ-206, DQ-212. As built.** The box is 122 high and scrolls inside.
- **DQ-214, DQ-247. As built**, three buttons, none filled. "Run **your** git hooks on Saffron's commits and pushes?", as
  Saffron is the one asking. The pre-push lines are as built, in the same strip as the other warnings.
- **DQ-215, DQ-240, DQ-258. Change.** Shorter, one fact each:
  - "Your git hooks run on this commit, outside the sandbox."
  - "A git hook or .gitattributes changed: what it holds runs at a later commit, outside the sandbox."
  - ".saffron/commands.yml changed: it says what agents can be allowed to run for a whole thread."
  - "GitHub Actions files changed: once pushed, they run on GitHub with the repository's secrets."
- **DQ-219. As built**, a row in the panel, with the labels "Report" and "Save". The field's accessible name says "Report
  folder in the project". No dialog is needed.
- **DQ-221. Change.** 46, as in `Main`. `WsDone` drew 44.5 by accident of its text and is corrected. Set the height, not the
  padding.
- **DQ-222.** Parked by the owner (issue #27). Nothing to answer.
- **DQ-223. As built**, in words, in both places.
- **DQ-225. As built.** The warnings are always whole and the body scrolls. At 960 by 640 the shorter lines leave it more room.
- **DQ-271. As built**, both sentences, in the refusal's look with the warn triangle. In the frame the second line only
  explains the two cases; the panel shows the one sentence.
- **DQ-288. Change.** "Saffron couldn't read the changes after that commit, so Commit is off." then "The commit itself was
  made." and **Read them again**.

## Refusals

- **DQ-220. As built.** One sentence each. A short refusal is the first part alone. A field at fault (no name or email, an
  empty message) also leaves Commit dimmed until it is put right.
- **DQ-277. Change.** Three parts, over the footer:
  - **What happened** (weight 500): "Nothing was committed: an agent could change a program git runs." The setting's name
    stands under it in Geist Mono.
  - **What to do**, always shown: the one way out that fits the cause, in the build's words. The `python -m` and `%f` causes
    keep theirs.
  - **Why**, folded, with the rest. It opens in place.
  - Program not found, settings file and hooks changed: as the frame. A push says "Nothing was pushed".
  - Issue #72: **Commit without hooks**, raised, in the hooks-changed refusal only. It is for this commit, asks nothing more,
    and doesn't change the project's answer. The commit's row then says "without hooks" in `warn`. For a push: Push without
    hooks, and the push's row says the same.
- **DQ-278. Change.** The same form, with the warn triangle, as the user may well have meant it. The unreadable address:
  "Nothing was pushed: Saffron can't read where large files would go." then "It can't compare the address in `.lfsconfig`
  with this thread's start. If it is right, push from a terminal. If not, undo any change to `.lfsconfig`."
- **DQ-279. Change.** The same form under the new-thread form: "No worktree was made: an agent could change a git hook of
  yours." The filter: "… a filter git runs.", with `filter.<name>.smudge` under it. Program not found: "No worktree was made:
  git couldn't find a program it runs." Each ends its second part with "Your text is kept."
  In the delete question the reason is a warn line, and the button says what happens: **Delete thread, keep worktree**.
- **DQ-285. Change.** The same form. New thread, settings: "No worktree was made: an agent could change your git settings."
  New thread, hook: as the frame; the second part is "Set it in a git settings file of yours outside the project, and keep what it runs
  outside too. Or choose My checkout. Your text is kept."
  Delete question, settings: "Saffron deletes the worktree's folder without git, and its branch stays." first, and the reason
  after it; the button stays Delete thread.
  Merged, kept: one line, "Merged, but the worktree is kept", with Why holding the built reason.

## Publish and push

- **DQ-243. As built**: "Waiting for you to publish", and Stages' Publish labels.
- **DQ-244. As built**, the caption with the host. Unavailable: the name and the reason, no switch. Several remotes: "Several
  remotes, and none is this branch's upstream. Set one with `git branch --set-upstream-to`". The other reasons as built.
- **DQ-245. As built.**
- **DQ-246. As built**, words and Cancel. The progress takes the footer, in place of the line and the button.
- **DQ-248. Change.** "The workflow waits for you to publish", Finish without publishing and Stop, both ghost, in a strip over
  the footer. The footer keeps one button. With nothing to commit it says Push.

## Pull requests

- **DQ-249. Change.** The caption says only where it goes: "In owner/repo on GitHub". The fields below show the rest. When the
  reason is the push's own, say "Nothing to push to yet" and don't repeat it. The other reasons as built. `WsDone` now has
  this switch off, as the build's own fixture does, so its button says "Commit and push".
- **DQ-250. Change.** The fields stand under the switch, 12 in from a 2 px rule in `border-color`, labelled Title and Body; the
  accessible names stay "Pull request title" and "Pull request body". Limits and the hidden-character refusal as built.
- **DQ-251. Change.** Open as a draft is the last line of that group. Caption as built.
- **DQ-252. As built**: the buttons, the progress and the refusals.
- **DQ-253. Change.** The four permissions are a list; the errors as built, under the field. Save is filled: nothing in the
  dialog is a warning. The saved-token line sits in the footer when there is nothing to commit, with Replace and Remove, and
  otherwise under the pull request's fields.
- **DQ-254. As built.**
- **DQ-255. As built**, "Opened pull request" and then the number as the link.
- **DQ-256. As built.** Marks: working dot while it waits or runs, ok tick, danger cross, open ring for none and for stopped,
  warn triangle for couldn't read.
- **DQ-257. As built**, the caption, the lines and the reasons. Marks: ok when removed, warn when kept after a merge, open ring
  when closed or timed out. The composer after removal: "This thread's worktree was removed after the merge. Start a new
  thread to go on."
- **DQ-259. As built.**
- **DQ-280. Change.** "Drafted from the commit message and 42 lines (1,900 characters) from developer." No "+".

## In the transcript

- **DQ-217, DQ-224. As built**, the divider row with an ok tick, the branch cut in its middle, the marks on the line under it.
