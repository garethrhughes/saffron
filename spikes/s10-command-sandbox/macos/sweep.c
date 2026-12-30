// Finds one run's processes, and ends them if asked. usage: sweep list|kill <the run's name> <a name given to nobody>
// A process is the run's if its sandbox allows the first name and refuses the second: many programs' sandboxes allow
// every name, so the first alone would pick programs that are not ours. A process can fork while
// it is looked for, so "none left" takes many looks in a row that find nothing.
#include <libproc.h>
#include <signal.h>
#include <stdio.h>
#include <string.h>
#include <time.h>

int sandbox_check(pid_t, const char *, int, ...);
// 0: allowed. 1: refused. Anything else is an error, and never a reason to end a process.
static int check(pid_t p, const char *name) { return sandbox_check(p, "mach-lookup", 2 | 0x40000000, name); }
static double now(void) { struct timespec t; clock_gettime(CLOCK_MONOTONIC, &t); return t.tv_sec + t.tv_nsec / 1e9; }

int main(int count, char **args) {
  if (count != 4) return 2;
  int end = !strcmp(args[1], "kill"), quiet = 0;
  static pid_t all[65536];
  for (double start = now(); quiet < (end ? 200 : 1);) {
    if (now() - start > 5) return 1;
    int found = 0, n = proc_listpids(PROC_ALL_PIDS, 0, all, sizeof all) / (int)sizeof(pid_t);
    for (int i = 0; i < n; i++) {
      if (all[i] <= 1 || sandbox_check(all[i], 0, 0) != 1 || check(all[i], args[2]) != 0 || check(all[i], args[3]) != 1) continue;
      found++;
      if (end) kill(all[i], SIGKILL); else printf("%d\n", all[i]);
    }
    quiet = end && found ? 0 : quiet + 1;
  }
  return 0;
}
