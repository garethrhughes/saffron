# 0092 — What the approving agent answers, and what runs without it

**Date:** 2026-12-31
**Status:** Accepted by the owner (Gareth Hughes), 2026-12-31: "Yes to all 5" (points 1 to 6; point 4 is a security exception). Points 7 to 9 are on record. Infosec's design review, 2026-12-31: REQUIRES CHANGES, taken into the brief. Points 10 to 12, R-109, R-110 and PIA 0009's addition answered by the owner the same day: "1. No, allow the risk, realistically models move faster than we'll be able to test them. Others yes". Points 1 to 3, what runs without asking, are built (2026-12-31); the rest isn't yet.
**Amends:** [0072](0072-allow-reading-and-builds-for-a-thread.md) point 1 (an allowance comes only from a card), [0086](0086-a-small-agent-answers-approvals.md) points 5, 7 and 8, [0068](0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md) points 1, 7 and 9 (what the agent sees of a refused site; a yes opens the whole network), and feature [0046](../features/0046-a-small-agent-answers-approvals.md) AC-6, AC-6a (sites are now stored), AC-15 and AC-16.
**Feature:** [0056](../features/0056-the-approving-agent.md) · **Direction:** [0088](0088-the-fixes-from-the-first-real-run-come-before-slice-8.md), points 4 and 5

## Context

In the first real run, 324 of 398 minutes were a wait for an approval. With the approving agent on, too much still reached the user: installs, a second network request after a refused one, and commands for sites already on their list. Plain `grep` and known tests cost a model call each.
The owner, 2026-12-30: "I don't want it to always come to me, defeats the point of the agent".

## Decision

1. **While the approving agent is on and can answer, plain reading and known builds and tests run without asking it or the user.** The forms are 0072's. Turning the switch on is what gives this, and it ends when the switch goes off. It isn't an allowance the user gave, and is never shown or stored as one.
2. **So do the project's own listed commands.** A repository's need the user's acceptance and the last commit; those an agent named, the acceptance; those Saffron found or the user wrote, neither. A project's own workflow step still asks once in the thread first (R-067).
3. **A command the user denied in the thread still comes back to them,** that exact command in that start folder. A message such as "don't run the tests" is not judged for what points 1 and 2 cover.
4. **Any program may be given the network by the approving agent, for the sites the asking agent names.** Those and the user's own list open, through Saffron's proxy, for that one command; never the whole network. Saffron no longer has to be able to read the whole command. An install script can so send project files to a named site, unseen: a security exception.
5. **The user's yes opens only the named sites too.** The whole network is a separate choice on the card.
6. **No limit on the number of network allows. A refused network request goes back to the agent,** and the user is asked after three refusals in a row.
7. **A request that needs only sites on the user's list isn't a network request.** Every command reaches those already.
8. **The approving agent is told the truth about `/tmp`,** and sees the thread's earlier commands that name the same path there, marked as an agent's words.
9. **What was answered is kept with who answered, which model, why, and the sites,** and is shown in a view of its own beside Changes.
10. **A model that hasn't passed the test answers for any program too, after a warning that says what that can cost.** A security exception, against infosec's advice; the owner's reason: "models move faster than we'll be able to test them".
11. **After the approving agent refused a command, builds, tests and listed commands go to it again,** until it allows one or the user sends a message.
12. **In a run it allowed with named sites, secret files that aren't in the last commit are shown empty and what can be sent to each site is limited.**

## Not chosen

- **Only known installers may name sites.** Every new tool would come back to the user.
- **Reading the user's messages for "don't run the tests" in Saffron itself.** It can't be done exactly, and a model call for each test run is what point 1 removes.
- **The whole network after a yes to named sites.** A wrong yes would then have no edge at all.

## Consequences

- **Positive:** the user is asked for what only they can answer. Fewer model calls.
- **Trade-offs:** programs that ignore a proxy fail with named sites; the user can still give the whole network.
- **Risks:** R-109 (what runs unasked) and R-110 (named sites for any program). R-100 and R-108 change with point 8.
- **The model's test:** points 4 and 8 change its instructions, so its pass ends until the owner has run the full test again. That change reaches `main` only with its pass.
