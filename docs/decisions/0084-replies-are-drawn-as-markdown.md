# 0084 — Replies are drawn as Markdown, by Saffron's own parser

**Date:** 2026-12-25
**Status:** Accepted on record (ADR 0042); the owner asked for it on 2026-12-24: "the chat should render things as markdown". Points 3 and 4 were told to the owner the same day. The owner accepted links and R-096 on 2026-12-25 ("Yea to all"). Built (feature 0041).
**Feature:** [0041](../features/0041-replies-as-markdown.md) · **Issue:** #87 · **Amends:** decision A-6 of feature 0001 (a fixed subset)

## Decision

1. **Saffron's own parser grows; no package is added.** The splitter works on text as it streams and gives the same blocks however
   the text was cut. A library parses a whole document and would have to run beside it. What is drawn is a named set (feature 0041),
   close to GitHub's Markdown; anything else stays as its source text, and nothing is ever dropped.
2. **Only a reply is drawn as Markdown.** The user's own messages, tool input and output, approval cards and returned values keep
   their exact text: what a user is asked to approve is never dressed up.
3. **A link opens only on the user's press, and only after its whole real address was shown.** Only `http` and `https`. A reply is text
   from outside: its link text can lie, and its address can carry the user's data to a stranger
   (R-096, PIA [0008](../privacy/0008-links-in-replies.md)).
4. **Nothing is fetched to draw a reply.** An image is shown as its text and address, as a link. **Amended 2026-12-29** (DQ-515; the owner, Gareth Hughes: "Yes to both"): the address stands after the link, in brackets, whole, and isn't pressed; only the words are.
   For an image inside a link the brackets say whose address it is, "(image: https://…)", and the link's dialog still compares its site with the image's address and warns when they differ. Built with round I of [feature 0047](../features/0047-the-2026-12-27-design-answers.md); not built yet.
5. **HTML is text.**

## Consequences

- A stored message is its source text, so threads that are there already are drawn the new way, and no migration is needed.
- `ILinkOpener` stays as it is for pull requests, with its narrow rule. Links in replies get an opener of their own.
- The parser is ours to keep right: its running time is linear in the text, and nesting has a limit.
