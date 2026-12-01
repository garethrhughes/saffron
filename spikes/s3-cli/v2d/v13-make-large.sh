#!/usr/bin/env bash
# V2d-13: with no network, a synthetic large repository: 100,000 text files (about 8 KB each, 800 MB) in 2,000
# folders three deep, one commit, packed as a clone would be. Usage: v13-make-large.sh <new folder under $V2D_ROOT>.
. "$(dirname "$(readlink -f "$0")")/common.sh"
case "$(readlink -m "$1")" in "$V2D_ROOT"/*) ;; *) echo "refusing: not under $V2D_ROOT"; exit 2;; esac
[ -e "$1" ] && { echo "exists"; exit 2; }; mkdir -p "$1"; W="$1"; mkdir -p "$W/home"
python3 - "$1" <<'PY'
import os, sys, random
root = sys.argv[1]; rnd = random.Random(20261201)
words = [''.join(rnd.choice('abcdefghijklmnopqrstuvwxyz_') for _ in range(rnd.randint(3, 12))) for _ in range(5000)]
n = 0
for a in range(20):
    for b in range(10):
        for c in range(10):
            d = os.path.join(root, f'mod{a:02d}', f'pkg{b}', f'unit{c}'); os.makedirs(d)
            for f in range(50):
                lines = []; size = 0; target = rnd.randint(2000, 14000)
                while size < target:
                    line = '    ' * rnd.randint(0, 3) + ' '.join(rnd.choice(words) for _ in range(rnd.randint(2, 9))) + ';'
                    lines.append(line); size += len(line) + 1
                with open(os.path.join(d, f'file{f:02d}.c'), 'w') as h: h.write('\n'.join(lines) + '\n')
                n += 1
open(os.path.join(root, '.gitignore'), 'w').write('*.o\nbuild/\n')
print(n, 'files')
PY
ugit -C "$1" init -q -b main; ugit -C "$1" add -A; ugit -C "$1" -c gc.auto=0 commit -qm "synthetic"; ugit -C "$1" gc -q
rm -rf "$1/home"; echo "made: $(du -sh "$1" | cut -f1), .git $(du -sh "$1/.git" | cut -f1)"
