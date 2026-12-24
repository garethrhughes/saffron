# 0008 — Privacy impact assessment: Links in replies

**Feature:** [0041](../features/0041-replies-as-markdown.md) · **Decision:** [ADR 0084](../decisions/0084-replies-are-drawn-as-markdown.md)
**Date:** 2026-12-25
**Author:** Claude (main session), planning feature 0041
**Screening answers that triggered it:** 2, 4

## What changes

A web address in an agent's reply can be opened in the user's browser: press the link, read the whole address, press Open in browser.
Until now such an address was text the user would have had to copy. Saffron itself makes no network call and fetches nothing.

## Data

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| The address, as the agent wrote it. It can carry anything the agent has read: text of the thread, code, a name | confidential (may be pii) | the reply; text from outside, such as a page or a server's answer, can steer it | to open the page the user chose | the user; on Open in browser, the site it names and whoever runs the way there (for `http`, anyone on that way); the browser and what it syncs with; for a moment, other accounts on this computer, which can normally read a program's arguments | the site's logs and the browser's history, both outside Saffron | theirs | the whole canonical address is shown first, with the host on its own line and a fixed sentence on what the site gets; only `http` and `https`; never logged; no page is fetched to draw a reply |
| The address on the clipboard | confidential (may be pii) | Copy address, in the dialog | to use it elsewhere | the user's programs | the desktop's clipboard | until something else is copied, or as a clipboard history keeps it | only on the user's press; no line break or hidden character in it |

## Necessity and proportionality

- **Why this data:** the address is what opens the page.
- **What less would do:** showing addresses as text only, as today. The user then copies them, and sees less about where they lead.
- **Alternatives considered and rejected:** opening at once on a press (a link's text can lie, and its address can carry data);
  loading images or page titles (tells a stranger that the reply was read).

## Transparency

- In the UI: the dialog, each time, with the sentence "The agent wrote this link. The site gets everything in this address, which can
  include text from this thread." (provisional), the characters it has when it doesn't fit, a line for `http`, and one for an address on
  this computer or the local network.
- Changelog: the entry says that links in replies can be opened after their address is shown.

## User rights

Saffron keeps nothing new: the address is part of the reply, seen, exported and deleted with the thread. What a site or browser keeps
is theirs.

## Harms to individuals

| Harm | Likelihood | Severity | Mitigation |
|---|---|---|---|
| Outside text steers an agent into writing a link whose address carries thread text to a stranger, and the user opens it (R-096) | Low | Medium | the dialog above; one canonical address is shown, copied and opened; nothing opens by itself |
| A link's text or a look-alike host leads the user to a false page | Low | Medium | the host in ASCII beside its readable form; a line when the text names another host |

## Confidentiality checks

- No agent, tool or command can open a link: only the dialog calls the opener.
- The address is never in a log, a crash record or an announcement beyond the dialog itself.

## Processors and transfers

None chosen by Saffron. The recipient is the site the user opens, wherever it is.

## Applicable regimes and lawful basis

legal review needed

## Residual risk and decision

- **Residual risk:** an encoded address looks like any other long one, so a user can open it without seeing what it carries (R-096).
- **Decision:** proceed with conditions
- **Conditions:** the owner confirms this assessment and answers for R-096 before stream B is merged; infosec reviews streams A and B as built.
- **Decided by:** Claude (main session), 2026-12-25, on Gareth Hughes's behalf, pending their review.

## Review

**Review by:** when a reply may show anything fetched, or 2027-12-25, whichever is sooner.
