# 0043 — Slice 6d: signing in to a web server through the browser

**Date:** 2026-12-25
**Status:** Built. Both streams passed their reviews (2026-12-26): infosec approved the part for `main` with two exceptions, R-094 and R-097's addition, both accepted by the owner on 2026-12-26 ("Yes"), and the code review's findings are fixed. Not yet tried with a real service. Infosec's review of the design (2026-12-25): REQUIRES CHANGES, 3 High, 9 Medium, 7 Low, all taken into the criteria below; re-checked the same day: APPROVED WITH COMMENTS, C-1 to C-4 and G-1 to G-3 also in.
**Decision:** [ADR 0083](../decisions/0083-connections.md), points 4 to 6 · **Proposal:** [0004](../proposals/0004-connections.md), section H
**Privacy:** PIA [0007](../privacy/0007-connections.md), whose review falls due with this part · **Risk:** R-094, R-097
**Builds on:** feature 0042 (6c: the web transport, the one way out, values tied to a place); spike V6, part (d); the opener of feature 0041

## Summary

Some web servers take no key: the user signs in on the server's own page and the server gives Saffron a token. The user presses Sign in on
the connection, sees which site will open, signs in in their own browser, and comes back to a connection that works. Nothing else ever opens
a browser. **It ends when** a server that takes no key is signed in to from the page and an agent uses it; with that, slice 6 ends.

## Scope

**In:** finding a server's sign-in service; signing in, renewing and signing out; the listener on 127.0.0.1; the page's states; a client id the
user enters. The user's own connections and an accepted project's.
**Out:** a client secret the user enters; a sign-in in a window of Saffron's own; device codes; Services (slice 10); Windows and macOS (slice 9).

## Acceptance criteria

**What starts a sign-in**

- **AC-1** Only the user's press on Sign in, on the connection's page, starts one. No turn, start-up, listing, renewal or background check opens a browser or a port. One sign-in at a time in the whole app.
- **AC-2** A connection can be signed in to when its server answered 401 or 403 and asks for it, and the connection has no `Authorization` header of its own in the file. A project's connection only while its file is accepted; a change of the file ends the sign-in and closes the port.

**Finding the sign-in service**

- **AC-3** Every request of a sign-in goes through 6c's one way out (WebGate): checked names, the checked address dialled, no redirect followed, no certificate download, the limits of size and time. A request of a sign-in never carries a key or a header of the connection's.
- **AC-4** All of it is https, with no exception, and a connection over http can't be signed in to; the page says why. An address of the sign-in leads to this computer only when the connection's own address names this computer. It leads into a private network only for the user's own connection, and only when the server itself was reached at a private address in this sign-in. For a project's connection, never into the private network. The check is made on each address dialled, for every document and every endpoint, at renewal and revocation too, which go by what the entry holds of this (AC-16). With a proxy it holds only for addresses typed as an IP.
- **AC-5** The server's details come from `resource_metadata` in the answer, which must be of the same scheme, host and port as the server; otherwise from `/.well-known/oauth-protected-resource` with the address's path, then without it. Their `resource` must be the connection's address. The one other case: it has the same scheme, host and port, no query, and a path that is a parent by whole segments, **and** the document was read at the well-known address that belongs to that `resource`. If the document came from elsewhere, Saffron reads that well-known address once and uses only what it says. Paths with an encoded slash, backslash or dot segment are refused. Only `https://host` and `https://host/` count as the same. When a parent is used, the dialog says that the access is for all of it. The value sent as `resource` is the accepted one, the same at opening, exchange and renewal.
- **AC-6** Of several sign-in services the first is used, and the page names it. Its details are asked for at the protocol's addresses, in its order. Their `issuer`, compared as the raw string, must be exactly the one asked for, with no query and no fragment. Without `S256` in `code_challenge_methods_supported` the sign-in ends. When the details have `protected_resources`, the server's `resource` must be in it. An endpoint with a user name, a password or a fragment is refused, and so is an authorization endpoint whose query has any parameter that Saffron sends, compared after decoding. Endpoints may be on another host than the issuer.
- **AC-7** Everything read is bounded: 64 KiB for each document, 2,048 characters for an address, 64 scopes of 256 characters, no key twice.

**How Saffron says who it is**

- **AC-8** In this order: the client id the user entered for the connection; registration with the service, when it offers it, as a native app with the name "Saffron", no secret, and this sign-in's exact return address, which the service's answer must hold; otherwise the page says that the service wants a client id, and has a field for one. A registration is made anew for each sign-in and kept with its token; its own management token and address are dropped. A client id of the user's is bound to the connection's address and to the issuer, and is never sent to another service.
- **AC-9** A service that gives a client secret has it kept with the token in the keychain, and it goes only to that service's token address and revocation address.

**The browser and the port**

- **AC-10** Before anything opens, a dialog says first who gets the access: "**evil.example** will be able to act as you at **accounts.example.org**. It asks for what is listed here. Saffron can't check that the two belong together." When another page opens, its host is in that sentence too: "…, or at **login.example.net**, whose page opens". When the service lists nothing, the sentence says instead that the service doesn't say what the access allows. When the hosts or their ports differ, this is a warning. It shows the issuer's host, its address when that has a path, and the host of the page that opens when that is another, each host with its readable form. Every scope is shown whole, with hidden characters replaced, as the service's own words. With `offline_access` it says that the access lasts until it is withdrawn. If the service differs from the last sign-in's, it says so and names both, by their addresses when they are at the same host. Open in browser has 0041's guard. An opener of its own has 0041's rules on form and launch and is reachable only from this dialog. The whole address is at most 8,192 characters, otherwise the sign-in ends; as it holds `state`, it is never shown, copied or logged.
- **AC-11** The order is fixed. Sign in reads the server's and the service's details, which contacts the service, and the page says so. Nothing is registered and no port opens before the press on Open in browser. Then: port, registration, browser. The listener is on 127.0.0.1 only, on a port the system picks and shared with no other socket, until the first valid answer, Cancel, leaving the app or five minutes; it is closed before the code is exchanged, and when any step fails. The dialog can be left; the connection's row says that Saffron waits. Another address for the connection, its removal, or a change of the accepted file ends the sign-in at every step, also during the exchange, and nothing is stored.
- **AC-12** It takes `GET` of one path with this sign-in's `state` (256 bits, compared in constant time). With registration, the path holds 128 random bits. With a client id of the user's it is the fixed path `/callback`, guarded by `state`, and the page shows the exact return address to register, `http://127.0.0.1/callback`. Anything else gets an empty 404 and changes nothing, as does an answer with `code`, `state`, `iss` or `error` given twice. At most 8 connections at once, 8 KiB of head, 5 s each; when all are taken, the oldest that sent no whole request is dropped. `Host` must be 127.0.0.1 with the port.
- **AC-13** The answer's page is Saffron's own fixed text, "You can go back to Saffron. It shows whether you are signed in.", with nothing of the request in it, no script, no link, and headers that forbid caching, framing and referrers. An error answer is told by a code of Saffron's, never by the service's text.
- **AC-14** The order is path, `state`, `iss`, then `error` or `code`. `iss` is as the protocol's version 2026-07-28 has it: when it is there it must be exactly the issuer; when the service says it sends one, it must be there. A right `state` with a wrong `iss` ends the sign-in, and nothing of the answer is shown.
- **AC-15** PKCE with S256, a fresh verifier each time. `resource` is sent when the page is opened, when the code is exchanged and at each renewal. The scopes are those of the server's 401, otherwise `scopes_supported` of the server's own document; `offline_access` is added when the service's details list it. An `id_token` is dropped unread, as it can hold a name and an email address.

**Tokens**

- **AC-16** The tokens, the client's id and secret, how the client identifies itself, the issuer, the token's and the revocation's addresses, the accepted `resource`, the granted scopes, and whether the server was reached at a private address when the user signed in are one entry in the keychain, tied to the connection and its exact address. Renewal and revocation use only what the entry holds; nothing is discovered again without the user's press on Sign in. In the database: the connection, the address, the issuer, when, and that a sign-in is needed; the last sign-in's service stays there after Sign out and goes at Remove. Never in a file, log, event, exception, process argument (but for the address the browser is opened with, see Known limits) or type's text.
- **AC-17** A token goes only in `Authorization: Bearer`, only to the connection's exact address, put there in 6c's last step. A token whose `token_type` isn't Bearer, or that can't be in a header, isn't used.
- **AC-18** A token that ran out, or a 401, is renewed without a browser, one renewal at a time for each connection and one for each access token. A call that got a 401 with an older token than the one kept now renews nothing. A new token that gets a 401 before any call succeeded with it leads to Sign in again. A new refresh token is stored before the access token is used; an answer without one keeps the old one. A renewal belongs to the entry it started from: if that was signed out, removed or replaced, or its address or acceptance changed meanwhile, the answer is dropped and never stored. Stop in a thread doesn't cancel a renewal; it has its own time limit. If the keychain refuses the new tokens, they are used from memory until Saffron closes, and the page says that the user must sign in again after that. If Saffron ends between the answer and storing it, the user signs in again. After `invalid_grant` the connection says Sign in again. After a fault of the network or a 5xx the tokens stay.
- **AC-19** The call that got the 401 isn't sent again: the agent is told that nothing was done, as 6c does for a 401, and the next call uses the new token. A listing may be asked again once.
- **AC-20** With no token, or one that can't be renewed, a server whose last answer asked for a sign-in is not contacted in a turn. The agent is told that the user must sign in, in Saffron's words.
- **AC-21** Another address for the user's own connection, whoever changed it, deletes its tokens, and the page says so. Sign out and Remove delete the entry first, as do Stop using this file and removing the project. For a project's connection the tokens are deleted when the user accepts a file with another address, or without the connection; until then a changed file withholds them, with no renewal, and they count again if the file is back at what was accepted. Sign in again uses nothing of the old entry but its granted scopes, to show what is new; after a Sign out the keychain refused, not those either, and everything shows as new. The old entry stays until the new tokens are here, and is then replaced in one write; a sign-in that ends otherwise leaves it as it was. The old tokens are then revoked if they belonged to a registration of their own; with a client id of the user's they are not, as some services would withdraw the new access too. When the service has a revocation address the tokens are revoked there, once, without holding up the user. If that failed or isn't offered: "Saffron has deleted the access here. The service may still count it; you can withdraw it there."
- **AC-22** 403 with `insufficient_scope`: the page says that the server wants more and offers Sign in again, with what was granted and what is asked for now together; the dialog marks which are new. Never by itself.

**A project's connection**

- **AC-27** The dialog names the project and says: "Whoever wrote this project chose this server. It can use this access at any time, not only when an agent asks." After a first sign-in, another service or more scopes, tools of a project's connection that were on Allow ask once again. For the user's own connection the dialog says how many tools are on Allow and how many agents have it.
- **AC-28** After any sign-in the page says: "If the page you signed in on never said that it was done, sign out."

**The page**

- **AC-23** States: Sign in needed, Waiting for your browser (with Cancel), Signed in (to which service, since when, Sign out), Sign in again, and why the last one ended. Each is reached by keyboard, is said to a screen reader, and has a geometry guard at both sizes.
- **AC-24** The field for a client id takes at most 512 characters, goes into the user's settings and not the file, and is bound to its address and issuer (6c, F-1). The field is offered only once the service's details have been read. It names the service's host, and the id is bound to that issuer. If the server names another service later, the id isn't used, and the page says so. A client secret can't be entered.

**Everywhere**

- **AC-25** Logs hold codes and the connection's opaque id only. A canary test covers the code, the state, the verifier, both tokens and the client's secret through logs, events, database, files, exceptions and crash records.
- **AC-26** Tests use a sign-in service in the test process, with a certificate of the test's own: the product has no http path for them. The test gives the transport its trust from outside; no setting, variable or build of the product can, which an architecture test holds, as in 6c. No test contacts anything outside this computer or opens a browser. Nothing waits on time (ADR 0056). Among them: a hostile tenant's document on a shared host; an honest service named by another host; an endpoint with a repeated parameter; Sign out and Stop during a renewal; endless 401s; a file changed during the exchange.

## Decided here

1. **Saffron's own sign-in code, not the library's.** 6c doesn't use the library's web transport, and spike V6 found that the library's sign-in allows http pages, registers again before it asks, ties no token to an address, and goes for a sign-in when a renewal only failed.
2. **No repeat of a call after a renewal** (AC-19): 6c's rule of one approved call, one request, stays whole.
3. **A registration for each sign-in,** as some services compare the return address with its port exactly.
4. **127.0.0.1 and not `localhost`,** which can lead elsewhere. The protocol's text names `localhost`, but its own examples have both.

## Known limits

- The address the browser is opened with can stand in its command line, which other accounts on this computer can normally read. It holds the path, `state`, the client's id and the code challenge. Someone who has these can start a sign-in of their own with the same challenge and send its answer to the port first: the verifier fits, and the user is then signed in to **the other's** account, where the agent sends its data. PKCE doesn't stop this, and no full remedy is known that ordinary services support (R-094; AC-28).
- A code in the browser's history is used up, and is of no use without the verifier.
- A hostile server can name an honest, well-known service, or a service of its own that opens a well-known one's page. Saffron shows who gets the access and can't check that the two belong together.
- Anyone can register the name "Saffron" with a service.
- A service that takes neither registration nor a client id of the user's can't be used. The protocol's newer way, a public file that says who the app is, is not in this part (see "For the owner").
- A service that allows only a return address with a fixed port can't be used, as the system picks the port.
- Saffron can't check who runs the page the user signs in on; it shows its host.
- A project's file that changes during a renewal withholds the access, and what the renewal gave is dropped and withdrawn. The service may have used up the old refresh token by then. So when the file is back at what was accepted, the user may have to sign in again.
- The system may ask the user which browser to use. That window is the system's: when the sign-in ends, it can stay, and what it opens later leads to a closed port.
- Cancel counts until the keychain has the new access, and at that very moment: it goes again, and the earlier one is put back. If the keychain doesn't take the earlier one back, or never let Saffron read it, the new one stays, as the user would have neither, and Cancel says that it came too late. If the keychain says of neither whether it has it, the earlier one is, except in the case below, used until Saffron closes, and the user signs in again after that. If the database doesn't take that either, the next start uses whichever one the keychain has, which can be the one the user cancelled; the row says that they are signed in, and Sign out deletes it.
- If Saffron couldn't read the earlier access, the keychain then fails on the new one, and it is locked straight after, the row stays signed in. The next start may use the new access, although the user was told that it wasn't kept. Sign out deletes it.
- Quitting gives the keychain five seconds, along with the servers. If a first sign-in is cut off, the next start says Sign in again. If one that replaces an earlier access is cut off, the row stays signed in, and the next start may use the new access; the earlier one isn't withdrawn then. Either way Sign out deletes what is there.
- While the keychain asks the user about one sign-in, everything else that changes an access waits for the answer: another connection's renewal, and the deletion after Sign out, Remove or a changed address. After Sign out the access is used for nothing from the press on. After Remove or a changed address, only once that change has its turn and the deletion begins: Remove ends the server first, and its goodbye is sent with the access.
- If Saffron closes before a Sign out has had its turn, the user is still signed in at the next start and has to sign out again.
- A Sign in that a Sign out took back is still checked against the connection's address when its turn comes. If the address changed meanwhile, the page can say so for that press, and a newer Sign in's question then waits behind Read and answer. Nothing wrong is sent. Found by reading, not reproduced.
- A service can give more than was asked for, and the page doesn't say so: the engine doesn't tell it.
- When both the database and the keychain refuse a Sign out, the access stays in the keychain and nothing says that it is to go. Nothing uses it while Saffron runs; after a restart it would be used again.
- If a project's file can't be read just after its new access was kept, Saffron signs out again: without the file nobody can say that the tools on Allow ask once more (AC-27).

## Where it goes

- `src/Saffron.Core/Connections`: the rules (`SignInRules`), the kept entry, the states, the one sign-in at a time.
- `src/Saffron.Mcp`: discovery, registration, exchange and renewal over WebGate; the listener (`SignInPort`), the only listening socket, held by a placement test.
- `src/Saffron.Contracts`: the page's actions and states. `src/Saffron.UI`: the page. An opener of its own beside 0041's, with the same rules, in the platform project.

## Streams

- **A, the engine:** AC-1 to AC-22 and AC-25 to AC-27. **B, the page:** AC-10, AC-23, AC-24, AC-27 and AC-28, with fakes. They merge together.

## For stream B

The engine is built; the page needs only `IConnectionSignIn`, `ConnectionRow.SignIn` and `ConnectionsState.SignInsLeft` (`src/Saffron.Contracts/Connections/ConnectionSignIn.cs`). `FakeWorld.SignIn` and `SignInRows` have each state.

**The question** (`Attempt.Question`; AC-10, AC-24, AC-27). Show all of it:

- `Server` first, who gets the access, and `Service`. `HostsDiffer` (a host or a port) makes it a warning. `Page` when it is there. Each with its `ReadableHost`. `ServiceAddress` when it has a path.
- Every one of `Scopes`, whole, with `IsNew` marked; `Lasts`; `ForAllOf`; `LastService` with both names, and when these are the same, both addresses (`LastServiceAddress`, `ServiceAddress`) as they are: it is another service at the same host.
- `ProjectName` with AC-27's sentence; otherwise `ToolsOnAllow` and `Agents`.
- `WantsClientId`: the field, the service's host, and `ConnectionSignInQuestion.ReturnAddress`. Open in browser waits for it. `ClientId` = `ForAnother`: say that the id isn't used, and why.
- Pass on the `Id` of the question that was drawn, never of a newer one.

**The row** (AC-23, AC-28):

- `State`, `CanStart`, `WhyNot`, `Service`, `Since`, and `Attempt.Step`. Reading contacts the server and its service, and the page says so before the press.
- **Show the row's state, not what a press returned.** Cancel can come too late, and the user is then signed in. Never say "cancelled" because `CancelAsync` returned. When it came too late it answers `NotAccepted` with a sentence.
- **After Sign out,** when the keychain didn't let the access go (`ValueNotDeleted`): the row says `Needed` and can start another sign-in, and the connection is also in `SignInsLeft`, where Sign out tries again.
- **After Sign out,** when it returns `NotSaved`: say that the access may be used again after a restart, and to press Sign out again.
- **After every sign-in:** "If the page you signed in on never said that it was done, sign out." R-094 counts on it, so take its mark out of the register when it is built.
- `MayCountAt`, `IsOnlyUntilClosed`, `WantsMore`, `WasDeletedForAddress`. `MayCountAt` can be there while the user is signed in: an access that came later wasn't kept, and wasn't withdrawn either. So the words can't be "you are signed out".
- `ConnectionsState.SignInsLeft`, for connections that are gone: `ProjectName`, `MayCountAt`, and Sign out while `IsKept`.

**Why one ended:** draw `Problem`, which is a sentence for each code in `SignInCodes`. It can stand beside Signed in, as an earlier access stays. The codes that need more than the sentence:

| Code | What the page adds |
|---|---|
| `sign_in_wants_client_id` | leads to the client id's field |
| `sign_in_changed` | nothing was kept; look at the connection |
| `sign_in_file_not_read` | the connections file can't be read or used now. Look at the file. An access that was kept already stays, but for a project's |
| `sign_in_not_kept`, `sign_in_not_saved` | an earlier access stays after the first; look at `State` |

A connection in a file that can't be read has no row, so its reason shows once the file can be read again.

## Stream B, as built

- **Where:** a part "Sign-in" on a web server's page (`ConnectionSignInViewModel`), the words in `SignInSentences`, the dialog in `SignInDialog`. A dialog can now hold details: they are the only part that scrolls, so who gets the access, a project's choice and the buttons stay in view. In the details Saffron's own short sentences come first, with the warnings that the access is for more than this connection's address and that the last sign-in was at another service; then what others choose the length of: hosts, addresses and, last, the scopes under how many there are. Three hosts of 253 of the widest letters fit so at 960x640, with two lines of the details, whatever the project is called: the title has one line, and the warning has at most 30 characters of the project's name, and none of a name with characters that can be much wider or higher than a letter. The details then have the connection's and the project's whole names.
- **The dialog opens by itself** only for the user who pressed Sign in and is still on that page. Otherwise the page has Read and answer. When what is asked changes, the dialog is drawn anew before it can be answered. Its other buttons than Cancel take no press in the first 0.4 seconds.
- **The client id's field is on the page** and not in the dialog; "Use my own client id" leads there.
- **AC-21's sentence is worded otherwise:** `MayCountAt` can also be an access that was never kept, so the page says "Saffron has deleted an access here, or didn't keep one. … may still count it; you can withdraw it there." While something is still in the keychain, no line says that it was deleted.
- **A project's connection** is told by its reference and not by `ProjectName`, which can be missing: AC-27's sentence is then there without the name.
- **A Sign out is asked for at the press,** and waits for no other change on the page, as those can wait for the keychain. Leaving the page doesn't take it back. A Sign in that was pressed before it and still waits is dropped, and no question opens by itself after it. Until the keychain has answered, the page says so and offers no Sign in.
- **Read and answer, Cancel, Sign in and Sign out take each other's place.** So when the buttons change, none takes a press, by the pointer or by a key, in the first 0.4 seconds after they are drawn, as in the dialog. A key that is only held down does nothing. The same goes for Sign out under "Sign-ins nothing uses", where the next row's button comes up when a row goes.
- **While a sign-in is under way,** the page asks for no button that isn't there: no "Sign in again to go on" and no "Press Sign out to try again".
- **A Sign out that couldn't be saved** can be pressed again on the connection's page, also after the row asks for a sign-in again.

## Designer questions

Provisional; the words are in `SignInSentences`.

| # | What |
|---|---|
| DQ-378 | The states' words in the list and by the name: Sign in needed · Sign in again · Asking how to sign in · Waiting for your answer · Opening your browser · Waiting for your browser · Finishing the sign-in |
| DQ-379 | The part "Sign-in": where it stands, between the address and the keys; its sentences; Sign in, Read and answer, Cancel, Sign out |
| DQ-380 | The dialog before the browser: who gets the access first, a warning when the hosts differ; the details in one area that scrolls; "new" beside a scope; Cancel, Use my own client id, Open in browser |
| DQ-381 | The field for a client id: the service's name over it, the return address with Copy, what Saffron can't take, Use this client id and Back |
| DQ-382 | What is added to why a sign-in ended |
| DQ-383 | "Sign-ins nothing uses", under the list, with Sign out while something is kept |
| DQ-384 | The dialog's warning when another page opens (", or at …, whose page opens … that they belong together") or nothing is listed ("The service doesn't say what the access allows."), and a project's choice as a second warning that doesn't scroll; the title on one line, with an ellipsis; a long project name cut at 30 characters there and whole in the details, as Connection |
| DQ-385 | "Last time you signed in at another service on the same host. Both addresses are below.", with Service last time and Service this time; Service's address when it has a path |
| DQ-386 | While something is still in the keychain: "…, so Saffron no longer uses the access." and "… may still count this access; you can withdraw it there." |
| DQ-387 | "Saffron couldn't make sure that this access is kept. When it closes, you have to sign in again." |
| DQ-388 | In "Sign-ins nothing uses": "Saffron still has something of it." It can be an access in the keychain, or only a client id in Saffron's settings, and the engine doesn't say which |
| DQ-389 | While a Sign out waits: "Signing out waits for your keychain." |
| DQ-390 | In the dialog's details, at the top: "The access is for more than this connection's address. The address is below.", and further down the address as "The access is for all of" |

## For the owner

1. **R-094, the port.** While the user signs in, for at most five minutes, Saffron listens on this computer for the browser's answer. Other programs here can reach that port but can't normally use what they find. One exception: a program or account that sees the address the browser opens could answer first and sign Saffron in to *its* account, and the agent's data would go there.
2. **Who gets the access (added to R-097), a security exception.** The server gets access to the user's account at the service and can use it without Saffron until it runs out or is withdrawn. The page lists what is asked for, in the service's own words. The service can say nothing about it, or give more. A dishonest server can name a well-known service, or a service of its own that opens a well-known one's page: the access can then be to the user's account there. The page names all of them first, and Saffron can't check that they belong together. For a project's server, whoever wrote the project chose it.
3. **How Saffron says who it is.** Registration (AC-8) should work with many services today, but the protocol has marked it as going away, not before the middle of 2027. The newer way needs a small public file on the web that names Saffron and its return address. Recommended: leave it out now and add it when a server the owner wants needs it.
4. **PIA 0007's rows for 6d.**

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | Tokens for the user's account at a server; which service and when they signed in |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | An agent acts through the user's own account at the server, within the tools' switches |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | Tokens stay until Sign out, Remove, Sign in again, another address, Stop using this file or the project's removal |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | The server's sign-in service, which can be another company's |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It keeps what the service gives and reads nothing out of it |

**Result:** PIA [0007](../privacy/0007-connections.md), brought up to date with this part and confirmed by the owner, 2026-12-26.
