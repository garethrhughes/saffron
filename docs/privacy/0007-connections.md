# 0007 — Privacy impact assessment: Connections

**Feature:** [0039](../features/0039-slice-6a-connections-engine.md) (6a), [0040](../features/0040-slice-6b-connections-screen.md) (6b, built), [0042](../features/0042-slice-6c-web-servers-and-import.md) (6c, built), [0043](../features/0043-slice-6d-browser-sign-in.md) (6d, built; its rows wait for the owner) · **Proposal:** [0004](../proposals/0004-connections.md)
**Date:** 2026-12-23
**Author:** the main session, planning slice 6
**Confirmed:** the rows on environment values and on what is kept about them, as changed below, by Gareth Hughes, 2026-12-23
**Screening answers that triggered it:** 1, 2, 4

## What changes

An agent can call MCP servers the user connects. What it sends reaches that server, and what comes back is stored in the thread
and goes to the model's provider. 6a is built: a local server gets the calls the user allows, by a card, in a thread or with
Allow in the file. A refused call's input is stored in the thread too, as every tool call's is. 6b is built: the values a local server
needs, in the keychain, a project's connections file, and the Connections page. Web servers and Import a config (6c, feature 0042) are built. Browser sign-in (6d, feature 0043) is built and waits for the owner: the user signs in on the server's own page and Saffron keeps the tokens. **The rows, harms and paragraphs marked 6d wait for the owner's confirmation.**

## Data

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| A call's input, a refused call's too | confidential | the agent | to use the tool | the user; the model provider, whose model wrote it; the server called, and whoever runs it, unless refused | event in `saffron.db`; the CLI's session files; the server's own rules | with the thread; at the server, its own rules | Ask me shows the exact input first; never logged |
| A call's result, such as the user's notes | confidential; can be pii | the server | the agent's work | the user; the agent; the model provider | event in `saffron.db` | with the thread | fenced as text from outside for the agent, shown to the user as text; cut at a size limit; never logged |
| A connection's id and its tools' names, descriptions and input schemas | confidential | the user's file; the server | so the agent knows the tools | the user; the agent; the model provider | memory; the CLI's session files on this computer; sent to the model provider (Anthropic) with each turn that is offered them | in the CLI's session files until the thread is deleted. Once a tool has been used, the CLI goes on sending its description in that thread's later turns, also after the connection or the grant is taken away (spike V6). At the provider, its own rules | caps on size; hidden characters in a description replaced; never in a log |
| The offered names, which hold the connection's id and the tool's name | internal | the user's file; the server | the CLI allows a tool by its name | **any account on this computer**, as a process's arguments can normally be read | the CLI's `--settings` argument | while the turn's CLI runs | no description, schema, input or secret is in it |
| A connection a turn went without: its id, a code, how many tools (`connection_left_out`) | internal | Saffron; the user's file | so the user knows an agent went without it | the user | event in `saffron.db` | with the thread | nothing the server wrote; the log has the code and number, not the id |
| How a tool on Allow was described when first seen: the connection's id, the tool's name, digests of the command, the description and the schema (`connection_definition`) | internal | Saffron, from the file and the server | so a tool that changes asks again | the user | `saffron.db` | until the tool is taken off Allow, or Remove, or the page sets it or its connection's command anew, which writes over it; or, once the connection is gone from the file, Saffron's next start at which the file has no problem | digests, never the server's text; the description and the input schema on the card of a changed tool are in memory only |
| A tool the user allowed in a thread, and a call sent without an answer yet: the connection's id, the tool's name, a digest or the call's number (`thread_connection_allowance`, `thread_connection_call`) | internal | the user's answer; Saffron | to let the tool through there; to ask before a call that may have taken effect is made again | the user | `saffron.db`; the allowance also as an event, with the connection's id | with the thread; an allowance until taken back, Remove, or the tool changes; a call until it is answered or the user allows another | not in a log |
| Connection definitions and switches | confidential | the user | to start a server and gate its tools | the user; for a project's file, anyone the project is shared with. The command and its arguments: other programs of the user's too and, as a process's arguments can normally be read, **any account on this computer** while the server runs | `.saffron/connections.yml`, `~/.saffron/connections.yml`. Saffron writes only the user's own | until removed | no secret in them, only the values' names, unless one was written among the arguments. The page takes a setting `NAME=value` out of the plain text and offers the keychain; it is saved as an argument only when the user presses **Leave it as an argument** (issue #86) or, in Import, chooses **Add it as it is** (6c, built). The page names those that are there already and offers to move them, and says to replace the old value at its service. Further on in one argument, one with a name in capitals (`export TOKEN=…`, `"TOKEN": "…"`) is asked about too, and the whole argument is left or taken out. Not recognised: a key under another option, `TOKEN: …`, `TOKEN = …`, and a lower-case name further on in an argument. A file Saffron wrote can be read by the user alone |
| A project's connections file as the user accepted it, word for word: ids, commands, arguments, names of values (`project_connections_file`; built in 6b, stream C) | confidential | the project's file | to use exactly what was accepted, and to show what changed | the user | `saffron.db` | until another content is accepted, Stop using this file, or the project is removed | no value in it, unless the file's author wrote a secret as an argument; not in a log |
| What the user set for a project's connection, and each project's agent given a connection: ids, tool names, agents' names, a digest of the way of running, the paths of allowed folders (`project_connection_switch`, `project_connection_folder`, `connection_agent`; built in 6b, stream C) | internal | the user | to let through only what they set | the user | `saffron.db` | until taken back, an accepted file runs the connection in another way, Stop using this file, Remove, or the project is removed. A grant of the user's own connection to a project's agent counts only for the way of running it was given for: a change on the page carries it to the new one; after a change by hand, or once the connection is gone from the file, it counts for nothing and is deleted at Saffron's next start at which the user's file has no mistake, or when a connection of that name is added | never in a project's file; not in a log |
| A project's name beside its connection (built in 6b, stream C) | internal | the project's folder | so a project's connection isn't taken for the user's own | the user; from the keychain's label, any program of the user's, also while the keychain is locked | the keychain item's label; the kept value's record; the event of what a turn went without | with the value; with the thread | not in a log |
| Environment values (built in 6b; since issue #86 also entered in the Add form, or taken from a pasted command line or an argument) | confidential | the user | to be let in | the user; the server they were entered for, which can pass them on, also in an answer, which is then kept in the thread and sent to the model's provider; any other program of the user's, another connection's server included, which can normally read them from the server while it runs and from the keychain while that is unlocked | OS keychain; the server's environment; if the server repeats one in an answer, the thread | until Delete, Remove or Replace, and in an answer with the thread; one that can't be deleted, or whose connection is gone from the file, is listed on the page until it is | never put by Saffron in a file, log, event, process argument or an agent's hands (canary tests); the page says who else can read one where it is entered; given only to the command, arguments and names they were entered for, until the user says otherwise; not in the system's journal when the server crashes, where the crash handler is one Linux pipes to. Two cases are left: a handler reached by a socket (`core_pattern` beginning with `@`), and a hard core-file limit that was already 0, which Saffron can't raise to 1 and logs (2303). The owner accepted that limit on 2026-12-23 |
| That a value is kept (built in 6b): the connection's id, the value's name, a digest of the way of running, whether its deletion is owed; for a web server also its whole address, to show the old one when it changes (6c, stream A) | confidential: a path can hold a secret | the user; Saffron | to give a value to nothing else, and never to forget one | the user. The keychain item's label and attributes hold the id and the name too, so any program of the user's can read those, also while the keychain is locked | `saffron.db` (`setting`, `connections.value.*`); the keychain | with the value. A record that can't be read is listed by its key, to be deleted; one whose key says nothing either is counted in the log. After a change of address the old one stays until the key is replaced, deleted or used again | no value and no length of one, unless a key is written in the address's path; not in a log |
| Keys of web servers (6c, built) | confidential | the user; a settings file the user imports | to be let in | the user; the server at the address they were entered for, which can repeat one in an answer, which is then kept in the thread and sent to the model's provider; any other program of the user's, from the keychain while that is unlocked | OS keychain; if the server repeats one, the thread | until Delete, Remove or Replace; at the server, its own rules | tied to the scheme, host and port; sent only over https; never in a file, log, event or process argument |
| Sign-in tokens of a web server (6d; **waits for the owner**): the access and the refresh token, with the client's id and secret, how the client identifies itself, the service's name and its token and revocation addresses, the server's own address as accepted, the granted scopes, and whether the server was reached at a private address | confidential | the sign-in service, after the user signed in in their browser | to be let in as the user | the user; the server the token belongs to gets the access token, and can repeat it in an answer: that is then kept in the thread and sent to the model's provider, as with a key; the sign-in service gets the rest; any other program of the user's, from the keychain while that is unlocked, and while it is locked the entry's label and id, which name the connection and its project | OS keychain, one entry for each connection; memory while it is used, and until Saffron closes when the keychain refuses new ones | until Sign out, Remove, another sign-in, another address, Stop using this file, or the project's removal. An access the keychain doesn't delete stays there, is used for nothing and is listed on the page until it is deleted. When a project's file changed, only withheld until the user accepts one. Then withdrawn at the service too, once, when it offers that. With a client id of the user's, an access that another replaces, or that came while an earlier one stays, isn't withdrawn, as some services would end the other too. A withdrawal under way when Saffron closes isn't waited for, and the notice that a service may still count an access is only in memory. What the service keeps is by its own rules | tied to the connection's exact address; https only; never in a file, database, log, event, exception or process argument (canary test). An identity token, which can hold a name and an email address, is dropped unread |
| Which service a connection is signed in to (6d; **waits for the owner**): the connection's scope and id, its address, the service's name, the last service's name, the project's name, when, whether a sign-in is needed, whether a deletion is still owed; and a client id the user entered, with the address and the service it is for | confidential: an address can hold a secret in its path | the sign-in; the user | to show it, to say when another service is asked for, and to give the client id to no other service | the user | `saffron.db` (`setting`, `connections.signin.*`) | until Remove, Stop using this file, or the project's removal; the last service's name stays after Sign out | no token; not in a log |
| The address the browser is opened with (6d; **waits for the owner**): the sign-in service's page, with the client's id, the scopes, the server's address, a random `state`, a random return path and a digest of the verifier | confidential | Saffron | to open the page the user signs in on | the user; their browser and its history; the sign-in service; as a process's arguments can normally be read, **any account on this computer** (R-094): while the browser starts, or as long as it runs when this is what started it | the browser's process argument; memory | in Saffron until the sign-in ends; in the browser, its own rules | never shown, copied or logged; of no use for the tokens without the verifier, which stays in memory. Its known limit is in R-094 |
| The user's IP address, the time, and the name "Saffron", at the sign-in service (6d; **waits for the owner**). Saffron contacts it when the user presses Sign in, before the page opens; at each renewal, without a press; and to withdraw an access: at Sign out and Remove, when a new sign-in replaces one, when a sign-in fails after the tokens came, and when an accepted file or a changed address deletes one, which can be without a press | internal | the connection itself | to sign in, renew and withdraw | the sign-in service's operator, which can be another company than the server's; the DNS service and a system proxy as for any web server | the service's own rules | the service's own rules | only the first service the server names, and only over https; the page says that Sign in contacts it |
| A web server's address (6c, built). It can name an account, or hold a secret in its path that Saffron doesn't recognise | confidential | the user; a project's file; an imported file | to reach the server | the user; the server; for a project's file, anyone the project is shared with; the DNS service learns the host's name, and a system proxy the host and port | the connections file; for a project, also the accepted copy in `saffron.db`; with each kept value, its record there | with the connection; the accepted copy as above; the record with the value | an address with a password or a key by name in its query is refused; never in a log |
| The number of a web server's session (6c, built) | internal | the server | the protocol needs it | the server | memory | until the session closes | length capped; never in a log |
| A settings file the user imports (6c, built), whole: other tools' settings and any password in it | confidential | the file the user picks | to find the servers in it | the user | memory only | what isn't a server is dropped as it is read; the rest when the list closes. Only the ticked servers are kept, as connections and values. The file itself is left as it is, keys included | at most 1 MB, read once; never in a log; a mistake is told by its line only |
| The user's IP address, the time of each contact, and Saffron's name as a client. With the newest version of the protocol the name of the tool called is in a header too, so the logs can have it of the site, of the site's own proxy, or of a company proxy that opens encrypted traffic (the user's ordinary proxy sees only the host and port); an input never is. Saffron contacts the server when an agent that has it starts a turn, or when the user presses Connect, so also when no tool is called | internal | the connection itself | needed to connect | a web server's operator | the server's own rules | the server's own rules | only servers the user added or accepted |

## Necessity and proportionality

- **Why this data:** a tool cannot answer without its input, nor an agent use an answer it does not see.
- **What less would do:** Off for each tool not wanted, and only the agents the user names.
- **Alternatives considered and rejected:** new tools on Allow, because what is sent would leave unseen.

## Transparency

- In the UI: the approval card, the tool's row, and the Connections screen, which says where a server is.
- For web servers (6c, built): beside a key the page says where it goes, and that the site sees the user's IP address and when Saffron connects. A project's question shows the whole address and what the site gets.
  The import list says what is taken from the file.
- For sign-in (6d; waits for the owner): before the browser opens, a dialog says which server gets the access and at which service, every scope as the service calls it, when it says, and otherwise that it doesn't say; and for a project's server that whoever wrote the project chose it.
- Help or documentation: proposal 0004 and ADR 0083.
- Terms or privacy policy: Saffron has none; each server has its own.
- Changelog: an entry with each part.

## User rights

- **See it:** each call and its result in the thread.
- **Export it:** no export of a thread exists yet (R-013).
- **Correct it:** at the server that holds it.
- **Withdraw a sign-in (6d):** Sign out deletes the tokens here and withdraws them at the service when it offers that; otherwise the page says that the user can withdraw it there.
- **Delete it:** deleting the thread; Delete for one value on the Connections page, Remove or
  Disconnect for a connection with all of its values. A value the keychain doesn't delete stays listed with Delete. Saffron cannot delete what a server kept. Taking a connection away
  does not take its tools' descriptions out of a thread that used them; deleting the thread does.

## Harms to individuals

| Harm | Likelihood | Severity | Mitigation |
|---|---|---|---|
| Private text is sent to a server's operator | Medium | High | Ask me by default, exact input shown; a grant per agent |
| Notes about other people reach the model provider | Medium | Medium | Only agents the user gave the connection; the user starts the thread |
| A server misuses the user's account on this computer (R-092) | Low | High | Only servers the user adds, imports or accepts; an imported file can have been written by an agent when it is in a project, and the list says so |
| A tricked agent sends what it has read, a project's secrets included, to a web server, or a project's author chose where it goes (R-097) | Medium | High | Ask me by default, exact input shown; the whole address shown before a project's file is accepted; the advice to keep tools that send things on Ask me |
| A key written into an imported command is saved in plain text, and any account on this computer can normally read it while the server runs | Low | Medium | looked for, and the keychain offered first; adding it as it is is the user's press, for one server at a time. A key Saffron doesn't recognise is not asked about: it is drawn on the list and written into the file in plain text, and the page says that not every key is recognised |
| A server the user signed in to uses the access by itself, or names a well-known service that isn't its own, or a service of its own that opens a well-known one's page (R-097; 6d, waits for the owner) | Medium | High | The dialog says first who gets the access, names the page that opens when that is elsewhere, and warns when the hosts or ports differ; every scope the service names is shown, or that it names none; a project's server is said to be the project author's choice; Sign out withdraws it where the service allows |
| The user is signed in to somebody else's account, and what agents send goes there (R-094; 6d, waits for the owner) | Low | High | A port for at most five minutes, on this computer only, with a random path and `state`; the page says to sign out if the page in the browser never said that it was done |
| Exposure to Saffron's operator | n/a | n/a | There is none |

## Confidentiality checks

- Logs carry a code, sizes and durations, and a server's own lines a connection's number; never its input, result, address or error output.
- A canary value in every secret is searched for in files, logs, events and arguments, as for the Claude token.

## Processors and transfers

Each server the user connects, wherever it is; and the model's provider, which already receives tool results and now
also the tools' names, descriptions and input schemas. A web server's operator is chosen by the user or by a project's author. With 6d a server's sign-in service is one more, chosen by the server, and it can be another company (waits for the owner). Saffron has no
agreement with them, and can delete its own copy, never theirs. The DNS service and a system proxy are the user's own or their network's, and learn what the row on
the address says.

## Applicable regimes and lawful basis

legal review needed

## Residual risk and decision

- **Residual risk:** a tool on Allow sends without being seen (never in a project's workflow, which always asks), a local server can do what the user can, and a web server's operator keeps what it gets by its own rules (R-092, R-093, R-097).
- **Decision:** proceed with conditions
- **Conditions:** infosec reviews every part; the canary test ships with 6a; the inventory is updated as each part is built.
- **Decided by:** Gareth Hughes, 2026-12-23 ("Yes. Those are fine"). They answered C-1 to C-4 the same day.
- **Confirmed later, 2026-12-23** (Gareth Hughes, "Yes, that's fine"): the tools' names, descriptions and input schemas go to Anthropic, and a used
  tool's description can keep being sent in that thread after the connection is removed.
- **Confirmed later, 2026-12-24** (Gareth Hughes, "Yes, that's fine", twice; ADR 0083, amendment 5): the three rows added with 6b's stream C: the accepted
  file kept word for word (a password its author wrote into a command too), what the user set for a project's connections, and the project's name, also in the keychain's labels. Since then a project's agent's grant of
  the user's own connection ends sooner: also when that connection is changed or taken out by hand.
- **Confirmed later, 2026-12-23** (Gareth Hughes, "Yes, that's fine"): what Saffron keeps of allowed tools and of calls without an answer; and
  that other accounts on the computer can normally see the names of an agent's connections and tools while it works.
- **Confirmed later, 2026-12-25** (Gareth Hughes, "Yea to all"): the rows marked 6c, with the two harms and the processors' paragraph. They were told of the whole address kept in the database with a key, and of
  a tool's name in a site's logs; and for import, that the whole picked file is read, other passwords in it included, and only the ticked servers are kept; that the original file keeps the keys; that an imported program runs as them outside the sandbox, and some download code that can change later without Saffron asking; that a file in a project can have been written by an agent, and Saffron warns; and that Saffron can't spot every key written inside a command, and one that stays there is saved as plain text and can normally be read by other accounts on the computer while the server runs.

## Review

- **2026-12-24, with 6b's page:** infosec found nothing new to confirm. The page keeps no new data, and the check of the last commit stays on this computer.

- **2026-12-24, with the Add form (issue #86):** the same data in another place on the page. A value can be entered before its connection is there; it is kept only together with the connection, and taken back when that isn't written.
  What is pasted is looked at on the page alone. Of a path with a space in it, Saffron asks the disk whether the file is there, never with a setting in it.

- **2026-12-25, planning 6c:** the rows marked 6c, two harms and the processors' paragraph are new. Confirmed by Gareth Hughes the same day (above).

- **2026-12-25, with 6c's stream A:** two things are not as planned, and were confirmed with the rest: the record of a web server's kept value has the whole address, not only its scheme, host and port;
  and the tool's name can be in the logs of the site, of its own proxy, or of a company proxy that opens encrypted traffic. The question to the owner named both.

- **2026-12-25, with the engine side of import:** nothing new to confirm. What isn't a server is dropped as it is read; the values and what the marks hide are in memory until the list closes or its connections are added. The log has that an import was made and how it ended.
  What the owner was told of import before they answered is under Confirmed later, above. That a row with a key Saffron doesn't recognise isn't asked about was added after the answer, and told to the owner the same day.

- **2026-12-25, with 6c's page:** nothing new to confirm. A key typed for a web server is in a masked field until it is handed over, the user looks at another connection, or the page closes. An address is read while it is typed, with no lookup and no contact. In the import list the page has what a mark hides only from the press on Show until Hide or the list's end.

- **2026-12-25, planning 6d:** the rows, harms and paragraphs marked 6d are new, and **wait for Gareth Hughes's confirmation**; nothing of 6d is in `main` before that. The design row it replaces said "Disconnect"; the page says Sign out.

- **2026-12-25, 6d as built:** the rows, harms and paragraphs marked 6d match the build and still **wait for Gareth Hughes's confirmation**. Changed after infosec's review of the page: an access the keychain doesn't delete is listed until it is deleted; the page says when a service doesn't say what the access allows; and it names the page that opens when that is at another host or port. A service can give more than was asked for, and the page doesn't say so.

**Review by:** the owner's answer on 6d, or 2027-12-25, whichever is sooner.
