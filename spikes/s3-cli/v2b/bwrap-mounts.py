"""Feature 0003 V2b-8/V2b-10: the sandbox's bwrap options for each command, in order, from a driver run's
strace.txt (--strace). --setenv values are dropped (the proxy credentials are in them); paths are kept, so
the output stays in the throwaway folder. usage: python3 -I bwrap-mounts.py <run folder>"""
import re, sys, os
for line in open(os.path.join(sys.argv[1], "strace.txt")):
    if 'execve("/usr/bin/bwrap", ["bwrap"' not in line: continue
    argv = line[line.index('["bwrap"'):line.index('], [') if '], [' in line else None]
    args = [a.encode().decode("unicode_escape") for a in re.findall(r'"((?:[^"\\]|\\.)*)"', argv)]
    i, out = 1, []
    while i < len(args):
        a = args[i]
        if a == "--setenv": out.append(f"--setenv {args[i+1]}=…"); i += 3; continue
        if a == "--unsetenv": out.append(f"--unsetenv {args[i+1]}"); i += 2; continue
        if a in ("--bind", "--ro-bind", "--dev-bind", "--bind-try", "--ro-bind-try"):
            out.append(f"{a} {args[i+1]}" + ("" if args[i+1] == args[i+2] else f" -> {args[i+2]}")); i += 3; continue
        if a in ("--tmpfs", "--dev", "--proc", "--sync-fd", "--info-fd", "--chdir", "--cap-drop", "--remount-ro", "--dir", "--file", "--symlink", "--perms"):
            out.append(f"{a} {args[i+1]}"); i += 2; continue
        if a == "--": out.append("-- <command>"); break
        out.append(a); i += 1
    print("\n".join(out)); print("=====")
