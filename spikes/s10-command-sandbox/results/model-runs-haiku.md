# S10 part C: model runs, `haiku`

Per task and condition: tasks passed, then means per run of shell calls, tool errors (a non-zero exit counts), turns and seconds; cost is the total in USD as the CLI reports it.

| Task | bash: passed | shell | errors | turns | s | run: passed | shell | errors | turns | s |
|---|---|---|---|---|---|---|---|---|---|---|
| T1 | 3/3 | 3.0 | 1.0 | 4.0 | 6.9 | 3/3 | 1.7 | 0.3 | 5.3 | 6.8 |
| T2 | 3/3 | 3.3 | 0.7 | 5.3 | 7.4 | 3/3 | 2.3 | 0.0 | 6.3 | 6.6 |
| T3 | 3/3 | 1.0 | 0.0 | 2.0 | 3.0 | 3/3 | 1.0 | 0.0 | 2.0 | 3.3 |
| T4 | 3/3 | 1.0 | 0.0 | 2.0 | 3.1 | 3/3 | 1.0 | 0.0 | 2.0 | 2.7 |
| T5 | 3/3 | 2.0 | 0.0 | 3.0 | 3.2 | 3/3 | 2.0 | 0.0 | 3.0 | 3.6 |
| T6 | 3/3 | 1.0 | 0.0 | 2.0 | 2.8 | 3/3 | 1.0 | 0.0 | 2.0 | 2.5 |
| **All** | **18/18** | 1.9 | 0.3 | 3.1 | 4.4 | **18/18** | 1.5 | 0.1 | 3.4 | 4.2 |

bash: total cost $0.0139; tools other than the shell used: ['Edit']; unknown tools tried: [].

run: total cost $0.0138; tools other than the shell used: ['Edit', 'Glob', 'Grep', 'Read']; unknown tools tried: [].

Failed runs:

