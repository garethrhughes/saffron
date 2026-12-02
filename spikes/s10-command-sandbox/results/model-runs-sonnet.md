# S10 part C: model runs, `sonnet`

Per task and condition: tasks passed, then means per run of shell calls, tool errors (a non-zero exit counts), turns and seconds; cost is the total in USD as the CLI reports it.

| Task | bash: passed | shell | errors | turns | s | run: passed | shell | errors | turns | s |
|---|---|---|---|---|---|---|---|---|---|---|
| T1 | 2/2 | 3.0 | 0.0 | 4.0 | 5.0 | 2/2 | 3.0 | 0.0 | 4.0 | 5.3 |
| T2 | 2/2 | 3.0 | 0.0 | 5.0 | 6.4 | 2/2 | 2.0 | 0.0 | 5.0 | 5.3 |
| T3 | 2/2 | 1.0 | 0.0 | 2.0 | 4.3 | 2/2 | 1.0 | 0.0 | 2.0 | 2.5 |
| T4 | 2/2 | 1.0 | 0.0 | 2.0 | 2.5 | 2/2 | 1.0 | 0.0 | 2.0 | 2.5 |
| T5 | 2/2 | 2.0 | 0.0 | 3.0 | 3.1 | 2/2 | 2.0 | 0.0 | 3.0 | 3.5 |
| T6 | 2/2 | 1.0 | 0.0 | 2.0 | 2.8 | 2/2 | 1.0 | 0.0 | 2.0 | 2.7 |
| **All** | **12/12** | 1.8 | 0.0 | 3.0 | 4.0 | **12/12** | 1.7 | 0.0 | 3.0 | 3.6 |

bash: total cost $0.1198; tools other than the shell used: ['Edit']; unknown tools tried: [].

run: total cost $0.1308; tools other than the shell used: ['Edit', 'Read']; unknown tools tried: [].

Failed runs:

