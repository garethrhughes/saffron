"""Real programs through the PTY. The shells have an empty HOME; nothing of the user's is read."""
from term import *
import xinput
home = OUT + "/home"
def shows(text, what="", t=8): return until(lambda s: any(text in l for l in s["screen"]), what or text, t)
def ok(name, text, t=8):
    s = shows(text, name, t); hit = any(text in l for l in s["screen"]); xinput.capture(f"{OUT}/{name.split()[0]}.png")
    check(name, hit, "" if hit else [l for l in s["screen"] if l][-4:])
open(home + "/a.txt", "w").write("".join(f"line {i} of the file\n" for i in range(1, 501)))
ask("size 100 30"); until(lambda s: s["cols"] == 100, "size")
xinput.click(20, 20); send("PS1='READY> '\r"); shows("READY>")
send("tput colors; stty size\r"); ok("bash sees its size", "30 100")
send("vim -u NONE -N a.txt\r"); ok("vim opens", "line 1 of the file"); send("G"); ok("vim G reaches the end", "line 500 of the file")
send("oadded"); xinput.key("Escape"); send(":wq"); xinput.key("Return")
s = until(lambda s: any("READY>" in l for l in s["screen"]) and not any("line 500" in l for l in s["screen"]), "vim quits")
check("vim edits, saves and restores the screen", open(home + "/a.txt").read().endswith("added\n") and any("30 100" in l for l in s["screen"]))
send("less a.txt\r"); shows("line 1 of"); send("/line 250"); xinput.key("Return"); ok("less searches", "line 250 of"); send("q"); shows("READY>")
send("htop -d 5\r"); ok("htop draws", "F10"); send("q"); shows("READY>")
send("top -d 1\r"); ok("top draws", "load average"); send("q"); shows("READY>")
send("clear\r"); send("sleep 100\r"); time.sleep(.3); xinput.key("z", ("Control",)); ok("bash Ctrl+Z stops a job", "Stopped"); send("kill %1; clear\r"); time.sleep(.3)
send("fish --no-config\r"); until(lambda s: any(l.rstrip().endswith(">") and "READY" not in l for l in s["screen"]), "fish prompt")
send("echo fish-$version"); xinput.key("Return"); ok("fish runs a command", "fish-4", 10)
send("fun"); xinput.key("Tab"); time.sleep(.6); s = state(); xinput.capture(OUT + "/fish-complete.png"); check("fish completes with Tab", any("func" in l for l in s["screen"]), [l for l in s["screen"] if l][-3:])
warn = [l for l in s["screen"] if "warning" in l.lower() or "could not" in l.lower()]; check("fish gives no terminal warning", not warn, warn)
ask("size 70 20"); time.sleep(.6); xinput.key("c", ("Control",)); send("stty size\r"); ok("resize reaches the shell", "20 70")
done()
