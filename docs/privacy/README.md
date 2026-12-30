# Privacy impact assessments

How this project screens changes for privacy and assesses the ones that need it:
[`RULES.md#privacy`](https://github.com/garethrhughes/skills/blob/main/RULES.md#privacy).
A PIA is an engineering and product assessment, not legal advice; *Applicable regimes
and lawful basis* is Gareth Hughes's field and reads `legal review needed` until filled.

- [`TEMPLATE-pia.md`](TEMPLATE-pia.md): copy to `NNNN-short-title.md` and add a row below.
- [`data-inventory.md`](data-inventory.md): the personal data the system holds.

**Adoption point:** feature documents from 0001, proposals
from 0001 (as recorded in `AGENTS.md`).

## The screening

Copy this into the feature doc or proposal (or, for a PR with no feature doc, its
PR-description draft) and answer every row:

```markdown
## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | one line |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | one line |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | one line |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | one line |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | one line |

**Result:** No PIA: one sentence saying why nothing here touches personal data.
```

With any "yes": `**Result:** PIA: [docs/privacy/NNNN-short-title.md](../privacy/NNNN-short-title.md)`.

## Who does what

| Step | Who | What |
|---|---|---|
| Feature doc, proposal | `create-feature`, `architect` | Fill the screening; any "yes" → the PIA, before implementation |
| PR with no feature doc | `developer` | Screening (and any PIA, headed `**PR:**`) before coding, in the PR-description draft |
| Implementation | `developer` | Builds only what the PIA lists; updates the PIA and inventory if the build differs |
| Review | `reviewer` | Applies the privacy gates in `RULES.md#privacy` |
| Infosec | `infosec` | Required with any PIA; reads it against the diff |
| Decision | Gareth Hughes | Fills the regimes field; confirms decisions taken on their behalf |

A guard is installed: `node --test scripts/__tests__/privacy-screening.test.mjs` (name the
file; a directory argument fails on current Node). It checks the mechanics (the screening
table, links, headings, the index), not that an answer is true.

## Open gaps

No code exists, so the inventory was seeded from the plan and has found nothing in the product
yet. What the plan itself leaves open:

- No export of a thread's history; Anthropic's region and retention are not yet cited (R-013).
- The database and blobs are not encrypted by Saffron (R-010).
- Reports are project files and can be checked in (R-011).
- A project's own Claude files may reach a run on the subscription-token path (R-004, open).
- Every deletion path in the inventory is planned, not built; none may be relied on yet.

## Index

| # | Title | Feature / proposal / PR | Decision | Date | Review by |
|---|---|---|---|---|---|
| [0001](0001-architecture-plan.md) | Architecture plan | Proposal [0001](../proposals/0001-architecture-plan.md) | proceed with conditions (confirmed by Gareth Hughes, 2026-11-30: "PIA is fine") | 2026-11-30 | Slice 1 landing, D-4 answered, or 2027-11-30, whichever is first |
| [0002](0002-skill-import-from-git.md) | Skill import from a Git address, and export | Feature [0012](../features/0012-slice-3e-skills-manager.md) | proceed with conditions (on Gareth Hughes's behalf, pending their review) | 2026-12-07 | The next release, or 2027-12-07 |
| [0003](0003-thread-titles-from-a-small-model.md) | Thread titles from a small model | Feature [0029](../features/0029-a-small-model-names-each-thread.md) | proceed (Gareth Hughes asked for the call, ADR 0070; assessment on their behalf, pending their review) | 2026-12-15 | The next release, or 2027-12-15 |
| [0004](0004-pushing-a-threads-branch.md) | Pushing a thread's branch | Feature [0035](../features/0035-slice-5b-publish-and-push.md) | proceed with conditions (infosec reviews 0035; on Gareth Hughes's behalf, pending their review) | 2026-12-21 | 5c, or 2027-12-21 |
| [0005](0005-pull-requests-on-github.md) | Pull requests on GitHub | Feature [0036](../features/0036-slice-5c-pull-requests-and-checks.md) | proceed with conditions (infosec reviews 0036; confirmed by Gareth Hughes, 2026-12-22) | 2026-12-22 | The next host adapter, or 2027-12-22 |
| [0006](0006-thread-titles-in-notifications.md) | Thread titles in notifications | Feature [0037](../features/0037-slice-5d-many-threads.md) | proceed with conditions (infosec reviews 0037; confirmed by Gareth Hughes, 2026-12-22) | 2026-12-22 | The next release, or 2027-12-22 |
| [0007](0007-connections.md) | Connections | Proposal [0004](../proposals/0004-connections.md) | proceed with conditions (confirmed by Gareth Hughes, 2026-12-23; 6c's rows, 2026-12-25; 6d's rows, 2026-12-26) | 2026-12-23, reviewed 2026-12-26 | 2027-12-26 |
| [0008](0008-links-in-replies.md) | Links in replies | Feature [0041](../features/0041-replies-as-markdown.md) | proceed with conditions (confirmed by Gareth Hughes, 2026-12-25) | 2026-12-25 | A reply that shows anything fetched, or 2027-12-25 |
| [0009](0009-a-small-agent-answers-approvals.md) | A small agent answers approvals | Feature [0046](../features/0046-a-small-agent-answers-approvals.md) | proceed with conditions, Gareth Hughes, 2026-12-28 | 2026-12-27 | When feature 0046 is built, when a provider is added, or 2027-12-28 |
| [0010](0010-your-own-commands-in-settings.md) | Your own commands in Settings | Feature [0047](../features/0047-the-2026-12-27-design-answers.md), round D | proceed with conditions, Gareth Hughes, 2026-12-28 | 2026-12-28 | A line that goes anywhere else, or 2027-12-28 |
| [0011](0011-a-thread-without-the-sandbox.md) | A thread without the sandbox | Feature [0057](../features/0057-a-thread-without-the-sandbox.md) | proceed with conditions (pending Gareth Hughes's review, after infosec's) | | When it is offered on a Mac, or 2027-12-31 |
