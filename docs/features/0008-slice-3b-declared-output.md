# 0008 — Slice 3b: declared output

**Date:** 2026-12-07
**Status:** Built on `main` (2026-12-07): Core and engine, the adapter (spawn contract 11, checked live on 2.1.337), and the thread view's placeholder rows (DQ-86; amended by [ADR 0049](../decisions/0049-applying-the-2026-12-07-design-answers.md): the designer's returned block replaced them). Infosec review: PASS WITH COMMENTS (2026-12-07), its Medium and Lows fixed (section 10). The returned block in the app is checked live by `check-live.sh` scenario S3-B (passed 2026-12-07, [feature 0010](0010-slice-3d-agents-screen.md), section 9). Owed: the CI Semgrep job's run.
**Source:** Manual: Gareth Hughes, 2026-12-07, "continue with next part of the slice", after 3a
([feature 0007](0007-slice-3a-agent-and-skill-files.md)) and the four-part split
([ADR 0048](../decisions/0048-slice-3-in-four-parts.md)). Decisions below are taken on his behalf and accepted on record
under [ADR 0042](../decisions/0042-what-comes-to-the-owner.md): each follows the handoff's accepted rule ("the runner asks
for that JSON at the end of every run and validates it; one retry if it doesn't parse, then the step fails",
`docs/design/README.md`) or the approved plan (proposal 0001, section 8, "The agent's interface").
**Related proposal:** [0001](../proposals/0001-architecture-plan.md), sections 8 and 11
**Related decisions:** [0006](../decisions/0006-provider-interface-claude-code-cli-first.md),
[0010](../decisions/0010-workflow-format-v1.md), [0011](../decisions/0011-thread-model.md),
[0048](../decisions/0048-slice-3-in-four-parts.md)

## Summary

An agent declares the JSON it returns (`returns:`, read since 3a; no `returns:` means `{ summary: text }`). From 3b every
turn of a thread that runs an agent asks the provider for that JSON, and Core checks the reply against the declaration.
A reply that does not match is asked for once more, in the same session, with the reasons; a second miss fails the
step and the thread, with Retry. A matching reply is recorded on the step's `step_finished` event and shown in the
thread under the agent's message as the fields it returned. Slice 4's conditions and the report read this JSON, never
prose.

## Background / Motivation

Workflow conditions (ADR 0010) and the step cards in the frames (WsDone: "Handed off", "Approved", the summary line,
the file) are all read from an agent's returned fields. 3a parses the declaration and converts it to JSON Schema
(`ReturnsDeclaration.ToJsonSchema`), but nothing asks for it. ADR 0048 put this part early because it is the riskiest:
how well the CLI holds to a schema decides whether slice 4 can rely on it.

## Scope

**In scope**
- Provider interface: `TurnRequest.OutputSchema`; a new provider event `OutputReturned` carrying the returned JSON.
- Core: a validator over `JsonElement` for the declaration's types; the check at the end of each agent turn; one retry
  in the same session; the step's outcome and the thread's state from it.
- Events: `step_finished` gains the returned JSON (completed) or the reasons (output not valid); a retry is a new
  `step_started` with `attempt: 2`. No new event kind (ADR 0011 is kept).
- The Claude Code adapter, **spawn contract 11**: `--json-schema` on every turn with a schema; the CLI's own
  `StructuredOutput` tool expected in `init`, allowed by the policy, and not treated as a tool call; the result's
  `structured_output` becomes `OutputReturned`.
- UI: the returned fields under the agent's message (a placeholder without a frame, section 6; amended by ADR 0049: drawn as ThreadReturned, DQ-86); the event log shows the
  outcome and the output's size, not its content.

**Out of scope**
- Workflows, conditions, the report, the run view's "raw JSON beside" (slice 4).
- A provider without structured output: Core builds the request the same way; only the Claude Code adapter exists
  (`ProviderCapabilities.StructuredOutput` is true for it). A provider that returns no `OutputReturned` gets the retry,
  then fails the step, as any other miss.
- Checking that a returned `path` exists in the working folder (the diff panel reads the snapshot, not the JSON).
- The built-in assistant: it declares nothing and is asked for nothing (AC-8).

## Acceptance Criteria

- **AC-1** A turn of an agent thread carries the agent's declaration as a JSON Schema; a turn of an assistant thread
  carries none.
- **AC-2** A reply that matches the declaration ends the turn `Done`; its `step_finished` carries the returned JSON and
  the thread shows each declared field and its value under the agent's message.
- **AC-3** A reply that does not match (no JSON, not an object, a missing or extra field, a wrong type, a value not in a
  `one_of`, more than 256 KiB) is asked for once more in the same session, with Saffron's fixed message naming each
  problem by field, except a field that is not declared: its name is the model's, so the reason names where it is ("The
  reply has a field that is not declared.") and not the field. The first attempt's `step_finished` says `output_invalid` with the reasons; a second `step_started`
  has `attempt: 2`.
- **AC-4** A second reply that does not match fails the step and the thread: `Failed`, code `output_invalid`, with
  Retry. Retry sends the agent the same fixed message again, as a new step.
- **AC-5** Every turn of an agent thread is checked, a reply as well as the first message (the design's "at the end of
  every run").
- **AC-6** The Claude Code adapter passes `--json-schema` on every such turn, including a resumed one (V3b-1), expects
  `StructuredOutput` in `init` only when it does, and reports the result's `structured_output`. A `StructuredOutput`
  call is never shown as a tool call, never asked about, and never a policy breach.
- **AC-7** Nothing of the returned JSON is logged; the event log lists `step_finished` with its outcome, the number of
  fields and the output's size in characters, never a value.
- **AC-8** No agent chosen: no schema, no check, no returned block; the thread is as in 3a.

## 1. The provider interface

- `TurnRequest.OutputSchema` (`string?`): a JSON Schema document, built by Core from the copy's declaration with
  `ReturnsDeclaration.ToJsonSchema()`; each field's `shows` becomes its `description`. Null for no schema.
- `OutputReturned(string Json) : ProviderEvent`: the provider's structured result, raw JSON text, emitted at most once,
  before `TurnCompleted`. A provider that returns structured output only as text emits nothing; Core treats the turn as
  a miss (no JSON).
- The adapter never validates against the schema itself; Core is the one judge, so every provider is checked the same way.

## 2. The check (Core)

`ReturnsValidator.Check(ReturnsDeclaration, string json)` returns the parsed object or a list of reasons. Reasons are
Saffron's own fixed sentences with the field's name and the expected type, never a returned value:

| Type | Accepts |
|---|---|
| `text` | a string, not only white space |
| `number` | a JSON number |
| `boolean` | `true` or `false` |
| `one_of` | a string equal to one of `values` |
| `path` | a relative path string: not empty, not rooted, no `..` part, no NUL |
| `paths`, `list` | an array of `path` / non-empty strings, at most 1,000 items |
| `objects` | an array of objects, each checked against `fields` as above (one level), at most 1,000 items |

Every declared field is required and no other field is allowed (as the schema says). The whole JSON is at most 256 KiB.

## 3. The turn, the retry and the step

- An agent thread's turn ends `Completed` from the provider: Core checks `OutputReturned`.
  - Valid: `step_finished { outcome: completed, output: <json> }`; the thread goes `Done`.
  - Not valid, first attempt: `step_finished { outcome: output_invalid, problems: [...] }`, then at once a new step,
    `step_started { attempt: 2 }`, sending on the same session Saffron's fixed message: "Your reply did not return the
    JSON your instructions declare. Problems: <reasons>. Return it again; change nothing else." The thread stays
    `Working` throughout. The message is not shown as the user's; the thread shows "Asked again: the reply did not
    match the declared fields" (section 6).
  - Not valid, second attempt: `step_finished { outcome: failed }` and `error { code: output_invalid, retryable: true }`;
    the thread goes `Failed`. Retry sends the fixed message again as attempt 1 of a new step (one more retry follows).
  - Not valid, first attempt, with no session to ask again in (the provider reported none): the step fails at once,
    `error { code: output_invalid_not_asked_again, retryable: true }`, and the card says only "The agent didn't return
    the fields it declares." (placeholder; review 0001, 3b n6).
  - A pause that lands as the first reply ends asks nothing again: the step ends interrupted (review 0001, 3b n5).
  - After a second attempt, the turn's end, its log lines (`runId`, `stepExecutionId`) and the snapshot after the turn
    belong to the second step, as the catch-up after a restart has them (review 0001, 3b m2).
  - A text value that is not valid text (a lone surrogate escape such as `\ud800`) is a reason like any other,
    "<field> is not valid text." ("The reply is not valid text." for a field name), and is asked for again (review 0001,
    3b m1; placeholder).
- A turn that fails or is stopped for any other reason ends as today; nothing is checked.
- The returned JSON is kept only in the `step_finished` payload (the event log, `saffron.db`), deleted with the thread.

## 4. The Claude Code adapter (spawn contract 11)

Checked on CLI 2.1.337 (section 9):

- `--json-schema <schema>` is per invocation: a resumed turn without it returns plain text (V3b-1). The adapter passes it
  on every turn whose request has a schema.
- With a schema, the CLI adds its own `StructuredOutput` tool, also under `--tools ""` (V3b-1). `init` must then list it
  beside the granted tools; without a schema it must not appear. The policy allows `StructuredOutput` by name (so it never
  reaches the bridge's `approve`); its `tool_use` is captured, not emitted as a `ToolCallStarted`, and never checked by
  `FolderToolPolicy`. Its `tool_result` is matched and dropped.
- The `result` line's `structured_output`, when present, becomes `OutputReturned` (its raw JSON); `result` text is not
  used for it.
- Text the model writes before calling `StructuredOutput` is still the agent's message. A turn whose only output is the
  structured result has an empty message: the thread shows no empty bubble, only the returned fields.

## 5. Events and the event log

- `step_started` gains `attempt` (1 or 2; absent means 1).
- `step_finished` gains `output` (the JSON object, completed only) and `problems` (the reasons, `output_invalid` only).
- The event log row for `step_finished`: `outcome`, `fields` (count), `output_chars`; for `output_invalid` the number of
  problems. Never a value or a reason's text (reasons name fields, which are the user's own words).

## 6. The thread

- Under the agent's message, a "Returned" block lists each declared field in declaration order: the field name, then
  the value. `text`: the text; `number`, `boolean`: the value; `one_of`: the value as a status mark; `path`, `paths`:
  Geist Mono, one per line; `list`: one per line; `objects`: one line per object, `field: value` joined by " · ".
  Long values wrap; the block has no scroll of its own.
- A miss that is asked again shows one line in `text-secondary`: "Asked again: the reply did not match the declared
  fields." A second miss is the failure card, with the code's sentence: "The agent did not return the fields it
  declares."
- **Amended by ADR 0049:** the frame ThreadReturned now draws this (DQ-86); what follows is the placeholder as first built.
- **No frame draws this.** It follows WsDone's step card (status mark, summary line, path) and is a placeholder until
  the designer answers DQ-86 (added to the plan's design gaps).

## 7. Checks before the build

| Id | Check | If it fails |
|---|---|---|
| **V3b-1** | `--json-schema` with `stream-json`: where the object arrives; with `--tools ""`; per turn on `--resume` | Record and adapt in the adapter |
| **V3b-2** | In Saffron's own bridged contract: `StructuredOutput` allowed by the policy does not reach `approve`, and no breach is raised | Answer it in the hub, allowed by name, and record it |
| **V3b-3** | A reply the CLI itself considers invalid against the schema: does the CLI retry, fail, or pass it through | Core's check stands either way; record what the CLI does |

## 8. Tests (AC traceability)

| AC | Tests |
|---|---|
| AC-1, AC-8 | Engine with the fake provider: the request's `OutputSchema` for an agent thread and none for the assistant |
| AC-2 | Engine: a valid `OutputReturned`; `step_finished` payload; thread items |
| AC-3, AC-4 | Engine: invalid then valid (two steps, `attempt: 2`, the fixed message); invalid twice (Failed, `output_invalid`); Retry. `DeclaredOutputTests` (review 0001): no session at the first miss; a pause as the first reply ends; pause, quit and a kill during attempt 2; the second step's log lines and snapshot; paging across the returned block |
| AC-5 | Engine: a reply turn is checked |
| §2 | `ReturnsValidatorTests`: each type accepted and refused; missing and extra fields; size cap; reasons name fields only; a field given twice; `objects` not a list, over 1,000 items, or holding a non-object; control, NUL, drive and backslash paths; a lone surrogate |
| AC-6 | `SpawnContractTests` (arguments with a schema, policy allows `StructuredOutput`, `init` expectation); adapter replay of a recorded `structured_output` stream; `StructuredOutput` not a tool call |
| AC-7 | Log canary: a returned value with a marker; the marker is in no log; event log rows have no value |
| UI | View-model tests for the returned block; the fidelity suite unchanged |
| Live | `saffron-harness turn --agent` on the real CLI: a valid reply on the first turn, and on a resumed turn |

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | The agent's returned JSON is stored in the `step_finished` event in `saffron.db` (class `confidential`, as the agent's messages are). Nothing of it is logged (AC-7) |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The JSON is the agent's own reply; the declaration's field names and `shows` reach the same provider as the instructions do since 3a |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | It is an event of the thread and goes with it, as every event does |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Same provider, same call; a retry is one more call of the same kind |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** one Yes (Q1), covered by the existing assessment [PIA 0001](../privacy/0001-architecture-plan.md): the event
log already holds the agent's messages; the data inventory's event row names the returned JSON (added with the build).

## Risks

- **The CLI's `StructuredOutput` tool is the CLI's own.** A change to its name or shape fails `init` (the tool list is
  checked) and the turn stops with `init_mismatch`, as for any tool change (R-055 for untested versions).
- **Every agent turn costs a structured reply,** and a miss costs one more call. The retry is capped at one per step.
- **A returned value is model output.** It is shown as text, never run, and never read as a path to open without the
  user; slice 4's conditions compare it, nothing executes it.

## Open Questions

None for the owner: the rule (every run, one retry, then the step fails) is the handoff's, accepted; the rest is
recorded here under ADR 0042. **DQ-86** (how a single-agent thread shows returned fields) goes to the designer.

## 9. Check results

Run 2026-12-07 on CLI **2.1.337** (not in `TestedVersions`, R-055), model haiku, the owner's login, in a scratch folder.

- **V3b-1: passes, with what the adapter must do.** `--json-schema '<schema>'` with `--output-format stream-json`: the
  CLI adds a tool `StructuredOutput` (in `init.tools`, also with `--tools ""`); the model calls it with the object as its
  input; the `result` line carries `structured_output` (the object) and `result` (the same object as text). With
  `--tools Read` the model read a file first, then called `StructuredOutput`. On `--resume` without `--json-schema` the
  reply was plain text and `structured_output` absent; with it, the object again. So the schema is passed on every turn.
- **Fixture.** One text-only turn with a schema was recorded on 2.1.337 and scrubbed into
  `Fixtures/structured-output.jsonl`: the model called `StructuredOutput` and wrote no text; `init.tools` was
  `[StructuredOutput]`; the tool's `tool_result` reads "Structured output provided successfully".
- **V3b-2: passes.** `saffron-harness turn --agent reporter` (project `.saffron/agents/reporter.md`: `model: haiku`,
  `tools: [Read, Glob]`, `returns:` summary text, status one_of, files paths), My checkout of a folder that is not a
  repository, under contract 11: the CLI got `--json-schema` and `allow: ["StructuredOutput"]`; `init` listed
  `[Glob, Read, StructuredOutput]`. The four `Read`/`Glob` calls went to `approve` (four `decision` rows);
  `StructuredOutput` did not, raised no breach and no tool row. `step_finished`: completed, 3 fields.
- **V3b-3: Core's check stands; the CLI passes a schema-valid reply through.** A second thread's first reply returned
  `files` as absolute paths (copied from `Glob`'s output). The schema says only "string", so the CLI accepted it; Core
  refused it (`output_invalid`, 4 problems), asked again on the same session (`step_started` attempt 2), and the second
  reply was valid. Since then the schema's description of a `path` or `paths` field says it is relative to the working
  folder; the next run returned relative paths at once. A reply the CLI itself refuses against the schema was not seen.
- **Resume: passes.** A second message on the first thread: `--resume` with `--json-schema`, the same `init`, a valid
  reply on the first attempt.
- **Logs: nothing returned.** The run's log holds no returned value and no reason's words.
- **Seen once, not reproduced:** a full `dotnet test` run of the solution hung in `Saffron.Engine.Tests` (killed after 10
  minutes). Three runs of that project alone and two more of the whole solution passed. Logged for the next run that
  hangs.
- About US$0.03 in all (three agent turns and the fixture's turn).

## 10. Infosec review

PASS WITH COMMENTS, 2026-12-07, on 4b52b23 and 27484fe. The four questions asked came out safe: a tool named
`StructuredOutput` is skipped only with a schema, and `init` must list exactly it beside the granted tools (MCP tools carry
the bridge's prefix, so the bare name is the CLI's own); no returned value reaches a reason, a log or an event log row;
returned values are plain label text. Semgrep was not run by the reviewer; the CI job runs it.

| Id | Finding | Done |
|---|---|---|
| M-1 | A schema past Linux's 128 KiB argument limit failed the spawn as `runtime_missing`, and the Providers card then said the CLI had changed | `returns:` over 64 KiB as a schema is refused when the file is read, with its line; E2BIG at spawn is `RuntimeIncompatible` `arguments_too_long`. The schema is written compact. Review 0001, 3b m3: Windows' 32,767-character command line is under the cap; its refusal (error 206) maps to `arguments_too_long` too, and the gap is risk R-062 |
| L-1 | A call id used twice (a `Read` and a `StructuredOutput`) would drop the `Read`'s result unchecked | A repeated id fails the turn, `tool_use_duplicate` |
| L-2 | The 256 KiB cap was on the reply, not on the escaped form kept | The validator returns the kept form (declaration order, escaped) and caps that |
| L-3 | A valid reply could hold 32,000 lines to draw | The thread draws 50 items of a list, then "And N more." |
| L-4 | Format characters (U+202E, U+200B) were allowed in a path | Refused, as control characters are |
| L-5 | Test gaps | Tests for each of the above, a `StructuredOutput` call without a schema (a breach), and its result with no call (unmatched) |
| I-1 | The schema is on the command line, readable in `/proc/<pid>/cmdline` by the same user | Accepted on record: the user's own agent definition (internal), as `--settings` already is |
| I-2 | A stream line has no length cap (before this slice) | Recorded; bounded by the model's output limit |
| I-3 | Slice 4 must check a returned path against the folder policy, links included, before using it | Carried to slice 4 |
| I-4 | Privacy screening | Nothing owed |

