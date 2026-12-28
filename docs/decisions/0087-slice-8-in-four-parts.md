# 0087 — Slice 8, authoring, in four parts

**Date:** 2026-12-29
**Status:** Proposed. The parts, their order and points 1 to 7 are decided on record ([ADR 0042](0042-what-comes-to-the-owner.md)) once the owner has answered [the questions](#for-the-owner), which decide points 8 to 10.
**Related:** proposal [0001](../proposals/0001-architecture-plan.md) §11 and §16; ADRs [0005](0005-app-data-sqlite-and-saffron-files.md), [0010](0010-workflow-format-v1.md), [0011](0011-thread-model.md),
[0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md), [0050](0050-the-skills-manager-comes-forward.md), [0071](0071-saffron-ships-only-developer-reviewer-and-workflow-author.md).
**Frames:** `Workflows`, `Agents`, `RunView`, `RunHistory`; DQ-3, DQ-10.

## Context

The slice's exit is "Build and edit a workflow without touching YAML". Today an agent, a skill and a workflow are files that the user writes as text; the Agents and skills page has the Markdown view, and Workflows and Run history are
on the rail without a page. The skills manager, once part of this slice, is built (ADR 0050). Core already parses each file to a model with line numbers, names a problem's line, and shows any run as Stages.
Nothing writes a workflow, and nothing changes one field of an agent's file.

## Decision

1. **Four parts.** Each ends in something that runs.

   | Part | Scope | Runs at the end | Depends on |
   |---|---|---|---|
   | **8a The agent form** | The Form view of `Agents`: when to use it, provider, model, where it is offered, tools, skills, what it returns with "Add a field" and "View as JSON Schema", instructions; Form and Markdown as two views of one unsaved text; Export | An agent made and changed with no Markdown written by hand | — |
   | **8b The Workflows page** | The rail's page: the list by place, the diagram of every block drawn from the file, the file's text beside it with its problems, New workflow, Duplicate, Run on a new thread | A workflow is read as a diagram, copied, changed as text and run | — |
   | **8c The diagram edits** | Add, move, change and remove a block; the block's own panel; the condition builder for loops and ifs; `with:` values | **The slice's exit:** a workflow built and run without touching YAML | 8a's writer, 8b |
   | **8d Runs** | Run again from here; the Run history page | A stage of an earlier run is run again, and the earlier run is still there | snapshots (0031) |

   8a and 8b don't touch each other and can be built side by side; so can 8d beside 8c.
2. **The file is the truth.** The form and the diagram edit the text, never a model that is written out again. A change replaces only the lines of what was changed: comments, order, blank lines and keys that Saffron doesn't know stay byte for byte.
   After each change the text is parsed again and must give exactly the model that was asked for; if not, nothing changes and the user is told to edit the text.
3. **A file with a problem still opens.** The text view has it with the problem's line. The form or the diagram shows what can be read, or says that it can't show the file, and never saves over it.
4. **Saving is the save there is.** It writes the whole file at once, refuses if the file changed on disk since it was read, and offers to look at both. A thread that has begun keeps its copy (ADR 0011).
5. **Saffron's own files are read-only.** Duplicate makes a copy in the project or for every project.
6. **The builder offers only what the engine accepts:** fields that an earlier step declares, comparisons that fit the field's type, and values from `one_of`. What the builder can't draw, such as nested all and any, is shown as text and kept.
7. **Nothing here gives a right.** The form can list a tool, as the file could; every command, edit and connection is asked for as before. A connection's tools stay granted on the connection (ADR 0083), and the form says so.
8. **Run again from here makes a new thread** in a worktree of its own, with the files as they were when that stage began. The earlier thread, its files and its branch aren't touched. *(question 1)*
9. **It uses the earlier run's own copies** of the workflow, the agents and the skills, and the same inputs. *(question 2)*
10. **It is refused, with the reason,** where the files can't be brought back: a snapshot that can no longer be read (R-044). What a snapshot never held (ignored files such as `node_modules`, nested repositories, very large files) is named before the start.
    Approvals, allowances and the switch that lets a model answer aren't carried over.

## For the owner

1. **Where does "Run again from here" run?** Proposed: in a new thread with a worktree of its own, so nothing that exists is changed. The other way, in the same thread, would put the files back over the work there is now.
2. **With which files?** Proposed: the workflow and agents as they were in that run, as the designer's note says "with the same inputs". The other way takes today's files, which is what one wants after correcting an agent, but earlier results may not fit
   them. Both could be offered in the dialog.
3. **Is Run history part of this slice?** Proposed: yes, as the last part. All threads already lists every thread; Run history adds the search, the filters by workflow and project, and how long each run took. It could wait for the schedules (slice 11).

## Consequences

- **Good:** the format and the engine don't change. Everything a user builds here can be read, reviewed and checked in as text.
- **Cost:** editing lines in place is harder than writing a file anew. It needs its own tests: every shipped and fixture file, changed at each field, differs in the lines of that field alone.
- **To be drawn:** `gate`, `run`, `publish` and `call` have only DQ-10's words for the diagram, `run` and `call` none; the minimum window for each page; a problem in the diagram; the dialog of Run again.
- **Privacy:** each part has its own screening before its code. Run again makes a second copy of a thread's inputs, in the same database; deleting either thread deletes its own.
- **Not in this slice:** drag and drop between blocks, undo beyond the text's own, a parallel block, `call` run by the engine, schedules, trying a detected check (issue #54).
