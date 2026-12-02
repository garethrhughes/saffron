"""Spike S10, part A: run one command in a Saffron-owned bubblewrap sandbox, with no root and no
nested user namespace, so it works under Ubuntu's AppArmor user-namespace restriction (Y-1).

Spike code, not product code: the product version is C# in the engine. x86_64 only.

usage: sandbox.py --work DIR [--hide PATH]... [--allow-unix] [--share-net] -- COMMAND...
       (as a library: build_filter(), bwrap_args(), run())

The policy, in one place:
- Namespaces: every one bwrap supports (user, ipc, pid, net, uts, cgroup). No network unless --share-net.
- Filesystem: / read-only; $HOME is an empty tmpfs except the working folder, bound read-write; /tmp and
  /run are private tmpfs per command; /dev minimal; /proc of the new pid namespace. --hide puts an empty
  tmpfs over a further path (the data folder, if it is outside $HOME).
- Environment: cleared, then PATH, HOME, LANG, TERM and TMPDIR only.
- Lifetime: --die-with-parent, --new-session; the pid namespace ends every process when its init dies.
- seccomp, applied by bwrap itself (--seccomp FD), so no helper and no nested namespace is needed:
  new namespaces (unshare, setns, clone with CLONE_NEW*), mounting, ptrace, keyrings, bpf,
  perf_event_open, userfaultfd, io_uring and AF_UNIX sockets fail with EPERM; clone3 fails with ENOSYS so
  libc falls back to clone, whose flags can be read; a foreign architecture or an x32 call kills the
  process.
"""
import argparse, os, struct, subprocess, sys, tempfile

AUDIT_ARCH_X86_64 = 0xC000003E
X32_BIT = 0x40000000
RET_ALLOW = 0x7FFF0000
RET_KILL_PROCESS = 0x80000000
EPERM, ENOSYS = 1, 38
def RET_ERRNO(e): return 0x00050000 | e

# x86_64 syscall numbers
NR = dict(socket=41, clone=56, ptrace=101, pivot_root=155, mount=165, umount2=166, add_key=248,
          request_key=249, keyctl=250, unshare=272, perf_event_open=298, setns=308, bpf=321,
          userfaultfd=323, io_uring_setup=425, io_uring_enter=426, io_uring_register=427,
          open_tree=428, move_mount=429, fsopen=430, fsconfig=431, fsmount=432, fspick=433,
          clone3=435, mount_setattr=442)
DENY_ALWAYS = ["ptrace", "pivot_root", "mount", "umount2", "add_key", "request_key", "keyctl", "unshare",
               "perf_event_open", "setns", "bpf", "userfaultfd", "io_uring_setup", "io_uring_enter",
               "io_uring_register", "open_tree", "move_mount", "fsopen", "fsconfig", "fsmount", "fspick",
               "mount_setattr"]
CLONE_NEW_MASK = 0x7E020000  # NEWNS | NEWCGROUP | NEWUTS | NEWIPC | NEWUSER | NEWPID | NEWNET
AF_UNIX = 1

# classic BPF
LD_W_ABS, JEQ_K, JSET_K, RET_K = 0x20, 0x15, 0x45, 0x06
OFF_NR, OFF_ARCH, OFF_ARG0 = 0, 4, 16  # struct seccomp_data; arg0's low 32 bits on little-endian

def ins(code, jt, jf, k): return struct.pack("<HBBI", code, jt, jf, k)

def build_filter(allow_unix=False):
    p = [ins(LD_W_ABS, 0, 0, OFF_ARCH),
         ins(JEQ_K, 1, 0, AUDIT_ARCH_X86_64),
         ins(RET_K, 0, 0, RET_KILL_PROCESS),
         ins(LD_W_ABS, 0, 0, OFF_NR),
         ins(0x35, 0, 1, X32_BIT),            # JGE: nr >= X32_BIT
         ins(RET_K, 0, 0, RET_KILL_PROCESS)]
    for name in DENY_ALWAYS:
        p += [ins(JEQ_K, 0, 1, NR[name]), ins(RET_K, 0, 0, RET_ERRNO(EPERM))]
    p += [ins(JEQ_K, 0, 1, NR["clone3"]), ins(RET_K, 0, 0, RET_ERRNO(ENOSYS))]
    # clone: deny if any CLONE_NEW* flag is set in arg0
    p += [ins(JEQ_K, 0, 4, NR["clone"]),
          ins(LD_W_ABS, 0, 0, OFF_ARG0),
          ins(JSET_K, 0, 1, CLONE_NEW_MASK),
          ins(RET_K, 0, 0, RET_ERRNO(EPERM)),
          ins(RET_K, 0, 0, RET_ALLOW)]
    if not allow_unix:
        # socket: deny AF_UNIX (arg0 == 1)
        p += [ins(JEQ_K, 0, 4, NR["socket"]),
              ins(LD_W_ABS, 0, 0, OFF_ARG0),
              ins(JEQ_K, 0, 1, AF_UNIX),
              ins(RET_K, 0, 0, RET_ERRNO(EPERM)),
              ins(RET_K, 0, 0, RET_ALLOW)]
    p.append(ins(RET_K, 0, 0, RET_ALLOW))
    return b"".join(p)

def bwrap_args(work, seccomp_fd, hide=(), share_net=False):
    home = os.path.expanduser("~")
    work = os.path.realpath(work)
    a = ["bwrap", "--unshare-all"] + (["--share-net"] if share_net else []) + [
         "--die-with-parent", "--new-session",
         "--ro-bind", "/", "/",
         "--dev", "/dev", "--proc", "/proc",
         "--tmpfs", "/tmp", "--tmpfs", "/run",
         "--tmpfs", home]
    for h in hide: a += ["--tmpfs", h]
    a += ["--bind", work, work, "--chdir", work,
          "--clearenv",
          "--setenv", "PATH", "/usr/local/bin:/usr/bin:/bin",
          "--setenv", "HOME", home, "--setenv", "LANG", "C.UTF-8", "--setenv", "TERM", "dumb",
          "--setenv", "TMPDIR", "/tmp",
          "--seccomp", str(seccomp_fd)]
    return a

def popen(work, command, hide=(), allow_unix=False, share_net=False, **kw):
    """Start COMMAND (a list) in the sandbox; returns the Popen. The filter goes in through a temp file's fd."""
    f = tempfile.TemporaryFile()
    f.write(build_filter(allow_unix)); f.flush(); f.seek(0)
    fd = f.fileno()
    args = bwrap_args(work, fd, hide, share_net) + ["--"] + command
    p = subprocess.Popen(args, pass_fds=(fd,), **kw)
    f.close()
    return p

def run(work, command, timeout=120, **kw):
    p = popen(work, command, stdout=subprocess.PIPE, stderr=subprocess.PIPE, **kw)
    try:
        out, err = p.communicate(timeout=timeout)
    except subprocess.TimeoutExpired:
        p.kill(); out, err = p.communicate()
        return 124, out, err
    return p.returncode, out, err

if __name__ == "__main__":
    a = argparse.ArgumentParser()
    a.add_argument("--work", required=True); a.add_argument("--hide", action="append", default=[])
    a.add_argument("--allow-unix", action="store_true"); a.add_argument("--share-net", action="store_true")
    a.add_argument("command", nargs="+")
    o = a.parse_args()
    p = popen(o.work, o.command, o.hide, o.allow_unix, o.share_net)
    sys.exit(p.wait())
