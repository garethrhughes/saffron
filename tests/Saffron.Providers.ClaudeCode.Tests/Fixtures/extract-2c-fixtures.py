#!/usr/bin/env python3
"""Makes the slice 2c stream fixtures from the section 11 recordings (feature 0004, section 11.1).

    python3 -I tests/Saffron.Providers.ClaudeCode.Tests/Fixtures/extract-2c-fixtures.py <recordings>

<recordings> is the throwaway folder the V2c checks ran in ($HOME/saffron-v2c.*): one folder per run, made by
spikes/s3-cli/v2b/driver.py (extended for 2c), each with stdout.tsv. The recordings themselves are not committed:
they name the machine, and strace files there hold the sandbox proxy's per-run credentials.

Scrubbing is the 2a script's (extract-2a-fixtures.py), applied with each run's working folder as {{cwd}}, then the
throwaway folder's name and its random suffix are replaced, as the 2b script does.
"""
import json
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from importlib import import_module

scrub = import_module("extract-2a-fixtures").scrub
write = import_module("extract-2b-fixtures").write

# fixture: (run, its working folder relative to <recordings>)
RUNS = {
    "project-canary-checkout-control.jsonl": ("v3ar", "canary/repo"),     # V2c-3 (a): isolation removed, no token
    "project-canary-worktree-control.jsonl": ("v3aw", "canary/wt"),       # V2c-3 (a): the same in the linked worktree
    "project-canary-skills-control.jsonl": ("v3asr", "canary/repo"),      # V2c-3 (a): also --disable-slash-commands removed
    "project-canary-checkout.jsonl": ("v3br", "canary/repo"),             # V2c-3 (b): the 2c contract, nothing loads
    "project-canary-worktree.jsonl": ("v3bw", "canary/wt"),               # V2c-3 (b): the same in the worktree
    "project-canary-checkout-login.jsonl": ("v4br", "canary/repo"),       # V2c-4 (b): with a login, two prompts
    "project-worktree-git-status.jsonl": ("v1", "data/worktrees/p1/t1"),  # V2c-1: git status asked, the sandbox fails (Y-1)
    "project-checkout-sandbox-config-lock.jsonl": ("v13", "repo"),        # V2c-13: a checkout, bwrap fails on .git/config.lock
    "project-git-commit-denied-by-cli.jsonl": ("v101", "data/worktrees/p1/t1"),     # V2c-10
    "project-compound-commit-denied-by-cli.jsonl": ("v102", "data/worktrees/p1/t1"),
    "project-git-c-push-reaches-bridge.jsonl": ("v103", "data/worktrees/p1/t1"),
    "project-gh-pr-denied-by-cli.jsonl": ("v104", "data/worktrees/p1/t1"),
    "project-glob-lists-git-config.jsonl": ("v15b", "repo"),              # V2c-15
    "project-grep-in-git-folder.jsonl": ("v15c", "repo"),
}


def main():
    recordings = pathlib.Path(sys.argv[1]).resolve()
    for name, (run, work) in RUNS.items():
        cwd = str(recordings / work)
        lines = [scrub(json.loads(raw.split("\t", 1)[1]), cwd)
                 for raw in (recordings / run / "stdout.tsv").read_text(encoding="utf-8").splitlines()]
        write(name, lines, recordings.name)


if __name__ == "__main__":
    main()
