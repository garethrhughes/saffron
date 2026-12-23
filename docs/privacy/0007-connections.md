# 0007 — Privacy impact assessment: Connections

**Feature:** [0039](../features/0039-slice-6a-connections-engine.md) (6a); each later part's brief links here · **Proposal:** [0004](../proposals/0004-connections.md)
**Date:** 2026-12-23
**Author:** the main session, planning slice 6
**Screening answers that triggered it:** 1, 2, 4

## What changes

An agent can call MCP servers the user connects. What it sends reaches that server, and what comes back is stored in the thread
and goes to the model's provider. In 6a's stream B the agent is offered the tools and no call is made yet; the rest of the table is the design.

## Data

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| A call's input | confidential | the agent | to use the tool | the user; the server called, and whoever runs it | event in `saffron.db`; the server's own rules | with the thread; at the server, its own rules | Ask me shows the exact input first; never logged |
| A call's result, such as the user's notes | confidential; can be pii | the server | the agent's work | the user; the agent; the model provider | event in `saffron.db` | with the thread | cut at a size limit; never logged |
| A server's names, descriptions and schemas for its tools | confidential | the server | so the agent knows the tools | the user; the agent; the model provider | memory, for the turn | the turn; at the provider, its own rules | caps on size; never in a log or event but for the name of a tool that was called |
| Connection definitions and switches | confidential | the user | to start a server and gate its tools | the user; for a project's file, anyone the project is shared with | `.saffron/connections.yml`, `~/.saffron/connections.yml` | until removed | no secret in them |
| Keys, environment values, sign-in tokens | confidential | the user; the server's sign-in | to be let in | the user; the server they belong to | OS keychain | until Remove, Disconnect or Replace | never in a file, log, event or process argument |
| The user's IP address and Saffron's name as a client | internal | the connection itself | needed to connect | a web server's operator | the server's own rules | the server's own rules | only servers the user added or accepted |

## Necessity and proportionality

- **Why this data:** a tool cannot answer without its input, nor an agent use an answer it does not see.
- **What less would do:** Off for each tool not wanted, and only the agents the user names.
- **Alternatives considered and rejected:** new tools on Allow, because what is sent would leave unseen.

## Transparency

- In the UI: the approval card, the tool's row, and the Connections screen, which says where a server is.
- Help or documentation: proposal 0004 and ADR 0083.
- Terms or privacy policy: Saffron has none; each server has its own.
- Changelog: an entry with each part.

## User rights

- **See it:** each call and its result in the thread.
- **Export it:** no export of a thread exists yet (R-013).
- **Correct it:** at the server that holds it.
- **Delete it:** deleting the thread; Remove or Disconnect for keys. Saffron cannot delete what a server kept.

## Harms to individuals

| Harm | Likelihood | Severity | Mitigation |
|---|---|---|---|
| Private text is sent to a server's operator | Medium | High | Ask me by default, exact input shown; a grant per agent |
| Notes about other people reach the model provider | Medium | Medium | Only agents the user gave the connection; the user starts the thread |
| A server misuses the user's account on this computer (R-092) | Low | High | Only servers the user adds or accepts |
| Exposure to Saffron's operator | n/a | n/a | There is none |

## Confidentiality checks

- Logs carry a connection's number, a code, sizes and durations; never its input, result, address or error output.
- A canary value in every secret is searched for in files, logs, events and arguments, as for the Claude token.

## Processors and transfers

Each server the user connects, wherever it is; and the model's provider, which already receives tool results.

## Applicable regimes and lawful basis

legal review needed

## Residual risk and decision

- **Residual risk:** a tool on Allow sends without being seen, and a local server can do what the user can (R-092, R-093).
- **Decision:** proceed with conditions
- **Conditions:** infosec reviews every part; the canary test ships with 6a; the inventory is updated as each part is built.
- **Decided by:** Gareth Hughes, 2026-12-23 ("Yes. Those are fine"). They answered C-1 to C-4 the same day.

## Review

**Review by:** 6a landing, or 2027-12-23, whichever is sooner.
