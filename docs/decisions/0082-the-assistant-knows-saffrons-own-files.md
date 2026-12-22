# 0082. The built-in assistant knows Saffron's own files, and an agent can check one

**Date:** 2026-12-23
**Status:** Accepted. The scope is the owner's (issue #40, agreed 2026-12-22): a skill for the built-in assistant, and a read-only
check that writes nothing. The points below settle what the scope left to the brief; accepted on record (ADR 0042).
**Amends:** [0071](0071-saffron-ships-only-developer-reviewer-and-workflow-author.md) point 1 (Saffron ships a second skill);
[0008](0008-process-boundaries.md) and [0038](0038-saffron-runs-commands-in-its-own-sandbox.md) in that `saffron-bridge` gets a third tool.
**Built:** 2026-12-23. Reviewed 2026-12-23: reviewer PASS WITH COMMENTS, infosec APPROVED WITH COMMENTS, fixed. What was settled while building is in the feature's "As built".
**Feature:** [0038](../features/0038-the-assistant-and-saffrons-own-files.md)

## Context

The user asked the built-in assistant for a missing `check` command. It did not know what a Saffron project command is, looked through the
repository and asked for documentation (issue #40). The knowledge ships with Saffron, but only `workflow-author` is given it. An agent that
does write a Saffron file cannot tell whether Saffron will load it: the user finds out later, on the Agents and skills screen.

## Decision

1. **A second shipped skill, `saffron-files`.** Short: what agents, skills, workflows and project commands are, where each file lives, which
   one wins when two share a name, its format and one example of each. For workflows it points to `saffron-workflows`.
2. **The built-in assistant gets both skills**, `saffron-files` and `saffron-workflows`, in every thread with no agent chosen. It reads them
   when it needs them; only their names and descriptions are sent each time. The thread keeps its own copy from its start (ADR 0011).
   An agent from a file is unchanged: it gets the skills it lists.
3. **The assistant's two skills come only from Saffron's own root.** A project's or the home folder's skill of the same name is not used
   for it. A cloned repository must not be able to put instructions into the default assistant by choosing a name.
4. **A third bridge tool, `check_saffron_file`.** It takes one path and answers whether Saffron would load that file, or the problem: the
   line and the reason. It uses the loaders the app uses, never a copy of their rules. It writes nothing, starts nothing, accepts nothing
   and changes no permission.
5. **Who is offered it:** the built-in assistant, and an agent given `saffron-files` or `saffron-workflows`. For any other agent it would be
   one more description in every turn, for no use.
6. **Which paths:** `.saffron/agents/<name>.md`, `.saffron/workflows/<name>.yml`, `.saffron/skills/<name>/SKILL.md` and
   `.saffron/commands.yml`, in the thread's own working folder. Anything else, a link on the way, or a file that is not a regular one is
   refused with one sentence. The loaders' size limits hold.
7. **What an answer may quote.** The problem as the app words it, which may name a key or a value from the checked file: the agent can read
   that file anyway. **Never the content of a file outside the working folder.** Checking a workflow also loads the agents it names, and some
   may be the user's own in `~/.saffron`, which agents cannot read. A problem in one of those is told as "the agent <name>, outside this
   project, does not load; the user can see why on the Agents and skills screen". Answers are at most 2,000 characters, control and hidden
   characters shown as marks.
8. **No question to the user, and a row in the transcript.** It does less than Read, which is not asked for in the working folder. One check at
   a time per thread, at most 10 seconds; past that it says that it could not check.
9. **For `commands.yml` it says that the file loads, not that it is accepted.** Only the user accepts one (ADR 0074 point 7).

## Alternatives considered

- **Everything in the preamble.** Sent on every turn of every thread, for something few threads need.
- **A tool that writes the file.** The owner left it out. The file tools and their approval already do this.
- **The check for every agent.** See point 5.
- **`saffron check` on the command line.** The sandbox would need Saffron's own binary and the user's `~/.saffron` in it.

## Consequences

- The spawn contract changes (13): one more allowed tool for the threads of point 5. Each tested CLI version is checked again.
- Assistant turns grow by two skill descriptions and one tool description. Measured: 1,612 characters
  on a first message of 19,694.
- An agent can learn whether an agent of a given name exists in `~/.saffron`, by naming it in a workflow and checking it. Names only, and
  the workflow would tell the same when it is started. Recorded for infosec.
- An agent can also learn whether such an agent returns a field of a name it guesses, by a `headline` or `body_from` that names it
  ([R-091](../risk-register.md)).
- For a workflow that loads and no task could start, the check says so too, with the start's own reason. It never promises a start.
- The two shipped skills must agree: the test of issue #41 covers the new one as well.
