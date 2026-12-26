using System.Diagnostics;
using System.Text;
using Porta.Pty;
using Spike.Terminal;

// Spike.Checks pty <out-dir> <child_report.py> | engine <file> | die <pidfile>
switch (args[0])
{
    case "pty": await PtyChecksAsync(args[1], args[2]); break;
    case "engine": EngineSpeed(args[1]); break;
    case "die": Die(args[1]); break;
}

static Dictionary<string, string> CleanEnvironment(string home) => new()
{
    ["HOME"] = home, ["USER"] = "spike", ["LOGNAME"] = "spike", ["SHELL"] = "/bin/bash", ["PATH"] = "/usr/bin:/bin",
    ["TERM"] = "xterm-256color", ["COLORTERM"] = "truecolor", ["LANG"] = "C.UTF-8",
};

static async Task PtyChecksAsync(string outDir, string report)
{
    // What must not reach the shell: a descriptor opened without close-on-exec, and variables set both ways.
    int leak = PosixPty.open("/etc/hostname", 0);
    PosixPty.setenv("SAFFRON_NATIVE_LEAK", "1", 1);
    Environment.SetEnvironmentVariable("SAFFRON_MANAGED_LEAK", "1");
    Console.WriteLine($"parent: leaky fd {leak}, {Directory.GetFiles("/proc/self/fd").Length} fds open");
    var env = CleanEnvironment(outDir);

    var clock = Stopwatch.StartNew();
    var pty = PosixPty.Spawn("/usr/bin/python3", ["-python3", report, outDir + "/posix.json", "wait"], env, "/usr/share", 101, 31);
    Console.WriteLine($"posix_spawn: {clock.Elapsed.TotalMilliseconds:F1} ms, pid {pty.Pid}");
    Until(pty.Read, "WAIT");
    pty.Resize(77, 22);
    Console.WriteLine("  resize seen by the child: " + Until(pty.Read, "WINCH", "\n").Trim());
    Console.WriteLine($"  exit status (7 wanted): {await pty.Exit}");
    pty.Close();

    using (IPtyConnection porta = await PtyProvider.SpawnAsync(new PtyOptions
    {
        App = "/usr/bin/python3", CommandLine = [report, outDir + "/porta.json", "wait"], Cwd = "/usr/share",
        Environment = env, InheritEnvironment = false, Cols = 101, Rows = 31,
    }, CancellationToken.None))
    {
        Until(porta.ReaderStream.Read, "WAIT");
        porta.Resize(77, 22);
        Console.WriteLine("Porta.Pty: resize seen by the child: " + Until(porta.ReaderStream.Read, "WINCH", "\n").Trim());
        porta.WaitForExit(5000);
        Console.WriteLine($"  exit status (7 wanted): {porta.ExitCode}");
    }

    // The whole session: an interactive bash (job control, so each job has its own process group), four kinds of child.
    File.WriteAllText(outDir + "/.bashrc", "PS1='READY> '\n");
    pty = PosixPty.Spawn("/bin/bash", ["bash", "-i"], env, outDir, 80, 24);
    Until(pty.Read, "READY>");
    pty.Write("sleep 9001 & nohup sleep 9002 >/dev/null 2>&1 & (trap '' HUP; exec sleep 9003) & setsid sleep 9004 & sleep 9005\r"u8);
    int[] members;
    clock.Restart();
    do members = [.. PosixPty.Session(pty.Pid)]; while (members.Length < 5 && clock.ElapsedMilliseconds < 5000);
    Console.WriteLine($"session kill: {members.Length} processes in the shell's session (shell and 4 sleeps; 9004 used setsid and left)");
    int[] outside = [.. Directory.GetDirectories("/proc").Select(Path.GetFileName).Where(n => int.TryParse(n, out _)).Select(n => int.Parse(n!)).Where(p => Command(p).Contains("sleep 9004"))];
    pty.Signal(PosixPty.Session(pty.Pid), PosixPty.SIGHUP);
    pty.Signal(PosixPty.Session(pty.Pid), PosixPty.SIGCONT);
    // bash -i defers SIGHUP until the foreground job is gone, which the same signal has just ended.
    Console.WriteLine($"  after SIGHUP: shell status {await pty.Exit.WaitAsync(TimeSpan.FromSeconds(5))}; left: {string.Join(", ", PosixPty.Session(pty.Pid).Select(Command))}");
    pty.Signal(PosixPty.Session(pty.Pid), PosixPty.SIGKILL);
    clock.Restart();
    while (PosixPty.Session(pty.Pid).Count > 0 && clock.ElapsedMilliseconds < 5000) Thread.Yield();
    Console.WriteLine($"  after SIGKILL: {PosixPty.Session(pty.Pid).Count} left; the setsid one still runs: {outside.Any(p => Command(p).Contains("9004"))} (stopped by the test)");
    pty.Signal(outside, PosixPty.SIGKILL);
    pty.Close();
}

static string Command(int pid)
{
    try { return File.ReadAllText($"/proc/{pid}/cmdline").Replace('\0', ' ').Trim(); }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
}

static string Until(Reader read, params string[] marks)
{
    var text = new StringBuilder();
    byte[] buffer = new byte[4096];
    foreach (string mark in marks)
    {
        while (!text.ToString().Contains(mark))
        {
            int n = read(buffer);
            if (n == 0) return text + " (ended)";
            text.Append(Encoding.UTF8.GetString(buffer, 0, n));
        }
    }
    return text.ToString();
}

// Saffron itself dies (SIGKILL): the kernel must hang the shell up, since the last holder of the master is gone.
static void Die(string pidFile)
{
    var pty = PosixPty.Spawn("/bin/bash", ["bash", "--norc", "-i"], CleanEnvironment(Path.GetDirectoryName(Path.GetFullPath(pidFile))!), "/", 80, 24);
    File.WriteAllText(pidFile, pty.Pid.ToString());
    pty.Exit.Wait();
}

static void EngineSpeed(string file)
{
    byte[] data = File.ReadAllBytes(file);
    foreach ((int cols, int rows) in new[] { (155, 14), (196, 43) })
    {
        for (int pass = 1; pass <= 3; pass++)
        {
            long before = GC.GetTotalMemory(true);
            var terminal = new XTerm.Terminal(Engine.Options(cols, rows));
            long allocated = GC.GetTotalAllocatedBytes();
            var clock = Stopwatch.StartNew();
            for (int at = 0; at < data.Length; at += 65536)
                terminal.Write(data.AsSpan(at, Math.Min(65536, data.Length - at)));
            double s = clock.Elapsed.TotalSeconds;
            Console.WriteLine($"{Path.GetFileName(file)} {cols}x{rows} pass {pass}: {data.Length / 1048576.0 / s:F0} MiB/s, {(GC.GetTotalAllocatedBytes() - allocated) / (double)data.Length:F2} B allocated per byte, {terminal.Buffer.Length} lines kept in {(GC.GetTotalMemory(true) - before) / 1048576} MiB");
            GC.KeepAlive(terminal);
        }
    }
}

delegate int Reader(Span<byte> buffer);
