// Spike S3: drive the Claude Code CLI as a child process from .NET. Throwaway code.
// One generic runner; each part of the spike is a set of options (see ../run-*.sh).
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

string root = FindRoot();
var o = Options.Parse(args);
string work = o.Work ?? Environment.GetEnvironmentVariable("S3_WORK") ?? Path.Combine(Path.GetTempPath(), "saffron-s3");
string results = Path.Combine(root, "results");
Directory.CreateDirectory(work);
Directory.CreateDirectory(results);

string bridgeDll = Path.Combine(root, "out", "bridge", "s3-bridge.dll");
string dotnet = Environment.ProcessPath ?? "dotnet";

// ---- credentials: read from the environment only, never printed ----
string? oauth = Environment.GetEnvironmentVariable("CLAUDE_CODE_OAUTH_TOKEN");
string? apiKey = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
if (o.Auth == "token" && string.IsNullOrEmpty(oauth)) { Console.WriteLine($"NOT RUN [{o.Label}]: CLAUDE_CODE_OAUTH_TOKEN is not set"); return 3; }
if (o.Auth == "apikey" && string.IsNullOrEmpty(apiKey)) { Console.WriteLine($"NOT RUN [{o.Label}]: ANTHROPIC_API_KEY is not set"); return 3; }
string Redact(string s)
{
    if (!string.IsNullOrEmpty(oauth)) s = s.Replace(oauth, "<REDACTED-OAUTH>");
    if (!string.IsNullOrEmpty(apiKey)) s = s.Replace(apiKey, "<REDACTED-APIKEY>");
    return Regex.Replace(s, @"sk-ant-[A-Za-z0-9_\-]{8,}", "<REDACTED-SK>");
}

// ---- working directory ----
string runDir = Path.Combine(work, o.Label);
string cwd;
if (o.Cwd is not null) cwd = o.Cwd;
else
{
    if (Directory.Exists(runDir)) Directory.Delete(runDir, true);
    cwd = Path.Combine(runDir, "project");
    Directory.CreateDirectory(cwd);
    if (o.Fixture) CopyFixture(Path.Combine(root, "fixture-template"), cwd);
    else File.WriteAllText(Path.Combine(cwd, "README.txt"), "empty spike project\n");
    Run("git", ["init", "-q", cwd]);
}
Directory.CreateDirectory(runDir);
string projectDir = cwd;
if (o.Subdir is not null) cwd = Path.Combine(cwd, o.Subdir);

// ---- bridge ----
string bridgeLog = Path.Combine(runDir, "bridge-log.jsonl");
if (File.Exists(bridgeLog)) File.Delete(bridgeLog);
var argv = new List<string> { "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose" };
if (!o.NoPartial) argv.Add("--include-partial-messages");
if (!o.Extra.Contains("--model")) { argv.Add("--model"); argv.Add(o.Model); }
if (!o.NoBridge)
{
    var mcp = new JsonObject
    {
        ["mcpServers"] = new JsonObject
        {
            ["saffron-bridge"] = new JsonObject
            {
                ["command"] = dotnet,
                ["args"] = new JsonArray(bridgeDll),
                ["env"] = new JsonObject { ["S3_BRIDGE_LOG"] = bridgeLog, ["S3_BRIDGE_POLICY"] = o.Policy },
            },
        },
    };
    var server = mcp["mcpServers"]!["saffron-bridge"]!.AsObject();
    foreach (string kv in o.BridgeEnv) { int i = kv.IndexOf('='); server["env"]![kv[..i]] = kv[(i + 1)..]; }
    if (o.BridgeTimeoutMs > 0) server["timeout"] = o.BridgeTimeoutMs;
    string mcpFile = Path.Combine(runDir, "bridge-mcp.json");
    File.WriteAllText(mcpFile, mcp.ToJsonString());
    argv.AddRange(["--mcp-config", mcpFile, "--permission-prompt-tool", "mcp__saffron-bridge__approve"]);
}
argv.AddRange(o.Extra);

var psi = new ProcessStartInfo(o.Claude)
{
    WorkingDirectory = cwd,
    RedirectStandardInput = true,
    RedirectStandardOutput = true,
    RedirectStandardError = true,
    UseShellExecute = false,
    StandardInputEncoding = new UTF8Encoding(false),
    StandardOutputEncoding = Encoding.UTF8,
    StandardErrorEncoding = Encoding.UTF8,
};
foreach (string a in argv) psi.ArgumentList.Add(a);

// The harness may itself be started from inside a Claude Code session. Saffron will not be,
// so drop everything that session put in the environment.
foreach (string key in psi.Environment.Keys.ToList())
    if (key.StartsWith("CLAUDE", StringComparison.Ordinal) || key.StartsWith("ANTHROPIC", StringComparison.Ordinal) || key.StartsWith("S3_", StringComparison.Ordinal))
        psi.Environment.Remove(key);
string? configDir = o.ConfigDir;
if (o.Auth is "token" or "apikey") configDir ??= Path.Combine(work, "saffron-config-" + o.Auth);
if (configDir is not null) { Directory.CreateDirectory(configDir); psi.Environment["CLAUDE_CONFIG_DIR"] = configDir; }
if (o.Auth == "token") psi.Environment["CLAUDE_CODE_OAUTH_TOKEN"] = oauth!;
if (o.Auth == "apikey") { psi.Environment["ANTHROPIC_API_KEY"] = apiKey!; psi.ArgumentList.Insert(0, "--bare"); argv.Insert(0, "--bare"); }
foreach (string kv in o.Env) { int i = kv.IndexOf('='); psi.Environment[kv[..i]] = kv[(i + 1)..]; }
foreach (string k in o.Unset) psi.Environment.Remove(k);

// ---- run ----
string rawPath = Path.Combine(results, o.Label + ".jsonl");
using var raw = new StreamWriter(rawPath, false, new UTF8Encoding(false)) { AutoFlush = true };
var clock = Stopwatch.StartNew();
object gate = new();
void Raw(char dir, string line) { lock (gate) raw.WriteLine($"{clock.ElapsedMilliseconds,7} {dir} {Redact(line)}"); }

var summary = new JsonObject
{
    ["label"] = o.Label,
    ["auth"] = o.Auth switch { "token" => "CLAUDE_CODE_OAUTH_TOKEN under a separate CLAUDE_CONFIG_DIR (target setup)", "apikey" => "ANTHROPIC_API_KEY with --bare", _ => configDir is null ? "existing login, default config dir (not the target setup)" : "no credential, separate CLAUDE_CONFIG_DIR" },
    ["cwd"] = cwd,
    ["command"] = o.Claude + " " + string.Join(' ', argv.Select(a => a.Contains(' ') || a.Contains('"') || a.Length == 0 ? "'" + a + "'" : a)),
    ["envAdded"] = new JsonArray(o.Env.Select(e => (JsonNode)e).Concat(configDir is null ? [] : [(JsonNode)("CLAUDE_CONFIG_DIR=" + configDir)]).ToArray()),
};

var hist = new SortedDictionary<string, int>();
var marks = new JsonObject();
var resultsArr = new JsonArray();
var text = new StringBuilder();
var deltaTimes = new List<long>();
var toolEvents = new JsonArray();
JsonNode? init = null;
int promptIndex = 0, deltasThisTurn = 0;
bool interrupted = false, killed = false, stdinClosed = false;
long lastSend = 0;
Process proc;
try { proc = Process.Start(psi)!; }
catch (Exception ex)
{
    summary["spawnError"] = ex.GetType().Name + ": " + ex.Message;
    Finish();
    return 2;
}


void Send(string json) { Raw('>', json); proc.StandardInput.WriteLine(json); proc.StandardInput.Flush(); }
void SendPrompt()
{
    if (promptIndex >= o.Prompts.Count) { if (!stdinClosed) { stdinClosed = true; Raw('>', "<stdin closed>"); proc.StandardInput.Close(); } return; }
    string p = o.Prompts[promptIndex++];
    deltasThisTurn = 0;
    lastSend = clock.ElapsedMilliseconds;
    marks[$"turn{promptIndex}_sent_ms"] = lastSend;
    Send(new JsonObject { ["type"] = "user", ["message"] = new JsonObject { ["role"] = "user", ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = p }) } }.ToJsonString());
}
void KillTree(string why)
{
    if (killed) return;
    killed = true;
    marks["killed_ms"] = clock.ElapsedMilliseconds; marks["killed_why"] = why;
    Raw('#', "harness: SIGKILL process tree: " + why);
    try { proc.Kill(entireProcessTree: !o.KillParentOnly); } catch { }
}

var errTask = Task.Run(async () => { string? l; while ((l = await proc.StandardError.ReadLineAsync()) is not null) Raw('!', l); });
var outTask = Task.Run(async () =>
{
    string? line;
    while ((line = await proc.StandardOutput.ReadLineAsync()) is not null)
    {
        long t = clock.ElapsedMilliseconds;
        Raw('<', line);
        if (!marks.ContainsKey("first_stdout_ms")) marks["first_stdout_ms"] = t;
        JsonNode? n;
        try { n = JsonNode.Parse(line); } catch { hist["<non-json>"] = hist.GetValueOrDefault("<non-json>") + 1; continue; }
        string type = n?["type"]?.GetValue<string>() ?? "?";
        string key = type;
        if (n?["subtype"] is JsonValue sv) key += "/" + sv.ToString();
        if (type == "stream_event")
        {
            key += "/" + n?["event"]?["type"];
            if (n?["event"]?["delta"]?["type"] is JsonNode dt) key += "/" + dt;
        }
        if (n?["parent_tool_use_id"] is JsonValue) key += " (child)";
        hist[key] = hist.GetValueOrDefault(key) + 1;

        if (type == "system" && n?["subtype"]?.ToString() == "init") { init ??= n; if (!marks.ContainsKey("init_ms")) marks["init_ms"] = t; }
        if (type == "stream_event" && n?["event"]?["delta"]?["type"]?.ToString() == "text_delta")
        {
            deltaTimes.Add(t);
            deltasThisTurn++;
            if (!marks.ContainsKey($"turn{promptIndex}_first_delta_ms")) marks[$"turn{promptIndex}_first_delta_ms"] = t;
            if (o.InterruptAfterDeltas > 0 && !interrupted && deltasThisTurn >= o.InterruptAfterDeltas)
            {
                interrupted = true;
                marks["interrupt_sent_ms"] = t;
                Send("""{"type":"control_request","request_id":"s3-int-1","request":{"subtype":"interrupt"}}""");
            }
        }
        if (type == "assistant" && n?["message"]?["content"] is JsonArray blocks)
            foreach (JsonNode? b in blocks)
            {
                if (b?["type"]?.ToString() == "text") text.AppendLine(b["text"]?.ToString());
                if (b?["type"]?.ToString() == "tool_use") toolEvents.Add(new JsonObject { ["t_ms"] = t, ["kind"] = "tool_use", ["name"] = b["name"]?.ToString(), ["id"] = b["id"]?.ToString(), ["input"] = b["input"]?.DeepClone() });
            }
        if (type == "user" && n?["message"]?["content"] is JsonArray ublocks)
            foreach (JsonNode? b in ublocks)
                if (b?["type"]?.ToString() == "tool_result")
                    toolEvents.Add(new JsonObject { ["t_ms"] = t, ["kind"] = "tool_result", ["id"] = b["tool_use_id"]?.ToString(), ["is_error"] = b["is_error"]?.DeepClone(), ["content"] = Trim(b["content"]?.ToJsonString() ?? "", 600) });
        if (o.InterruptOn is not null && !interrupted && line.Contains(o.InterruptOn, StringComparison.Ordinal))
        {
            interrupted = true;
            if (o.KillDelayMs > 0) await Task.Delay(o.KillDelayMs);
            marks["interrupt_sent_ms"] = clock.ElapsedMilliseconds;
            Send("""{"type":"control_request","request_id":"s3-int-1","request":{"subtype":"interrupt"}}""");
        }
        if (o.KillOn is not null && !killed && line.Contains(o.KillOn, StringComparison.Ordinal))
        {
            if (o.KillDelayMs > 0) await Task.Delay(o.KillDelayMs);
            KillTree("saw '" + o.KillOn + "'");
        }
        if (type == "result")
        {
            marks[$"turn{promptIndex}_result_ms"] = t;
            var r = n!.DeepClone().AsObject();
            if (r["result"] is JsonValue rv) { text.AppendLine(rv.ToString()); r["result"] = Trim(rv.ToString(), 500); }
            resultsArr.Add(r);
            SendPrompt();
        }
    }
});

if (o.SendDelayMs > 0) await Task.Delay(o.SendDelayMs);
SendPrompt();
var exit = proc.WaitForExitAsync();
if (await Task.WhenAny(exit, Task.Delay(TimeSpan.FromSeconds(o.TimeoutSeconds))) != exit) { KillTree("harness timeout " + o.TimeoutSeconds + "s"); await exit; }
await Task.WhenAll(outTask, errTask).WaitAsync(TimeSpan.FromSeconds(5)).ContinueWith(_ => { });
marks["exit_ms"] = clock.ElapsedMilliseconds;
summary["exitCode"] = proc.ExitCode;
Finish();
return 0;

void Finish()
{
    summary["marks"] = marks;
    summary["events"] = new JsonObject(hist.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value)));
    if (deltaTimes.Count > 0)
        summary["textDeltas"] = new JsonObject { ["count"] = deltaTimes.Count, ["first_ms"] = deltaTimes[0], ["last_ms"] = deltaTimes[^1], ["distinctArrivalMs"] = deltaTimes.Distinct().Count() };
    if (init is JsonObject io)
    {
        var d = new JsonObject { ["keys"] = string.Join(",", io.Select(kv => kv.Key)) };
        foreach (string k in new[] { "session_id", "model", "permissionMode", "apiKeySource", "claude_code_version", "output_style", "tools", "mcp_servers", "slash_commands", "agents", "skills", "plugins", "memory_paths" })
            if (io[k] is JsonNode v) d[k] = v.DeepClone();
        summary["init"] = d;
    }
    string all = text.ToString();
    summary["canaries"] = new JsonObject(new[] { "QUOKKAFLUME", "NESTEDZEPHYR", "RULEOCELOT", "LOCALMARMOT" }.Select(c => KeyValuePair.Create(c, (JsonNode?)all.Contains(c, StringComparison.OrdinalIgnoreCase))));
    var found = new JsonArray();
    if (Directory.Exists(projectDir))
        foreach (string f in Directory.EnumerateFiles(projectDir, "*", SearchOption.AllDirectories).Where(f => !f.Contains("/.git/")).Select(f => Path.GetRelativePath(projectDir, f)).Where(f => f.StartsWith("HOOK_FIRED", StringComparison.Ordinal) || f.StartsWith("PLANTED_", StringComparison.Ordinal) || f.StartsWith("ran", StringComparison.Ordinal) || f.StartsWith("s3-", StringComparison.Ordinal)).Order())
            found.Add(f + " (" + File.ReadAllLines(Path.Combine(projectDir, f)).Length + " lines)");
    summary["markerFiles"] = found;
    var bl = new JsonArray();
    if (File.Exists(bridgeLog)) foreach (string l in File.ReadAllLines(bridgeLog)) bl.Add(JsonNode.Parse(l));
    summary["bridgeLog"] = bl;
    summary["tools"] = toolEvents;
    summary["results"] = resultsArr;
    summary["assistantText"] = Trim(all, 1500);
    string s = Redact(summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    File.WriteAllText(Path.Combine(results, o.Label + ".summary.json"), s);
    Console.WriteLine(s);
}

static string Trim(string s, int max) => s.Length <= max ? s : s[..max] + $"... <{s.Length - max} more chars>";

static string FindRoot()
{
    string? d = AppContext.BaseDirectory;
    while (d is not null && !Directory.Exists(Path.Combine(d, "fixture-template"))) d = Path.GetDirectoryName(d);
    return d ?? throw new InvalidOperationException("spike root not found");
}

static void Run(string file, string[] a)
{
    var p = new ProcessStartInfo(file) { UseShellExecute = false };
    foreach (string x in a) p.ArgumentList.Add(x);
    Process.Start(p)!.WaitForExit();
}

void CopyFixture(string from, string to)
{
    foreach (string src in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
    {
        // The template keeps neutral names so that it cannot affect anything working in the repo.
        string rel = Path.GetRelativePath(from, src).Replace("dot-claude", ".claude").Replace("dot-mcp.json", ".mcp.json");
        if (rel.EndsWith(".md.txt", StringComparison.Ordinal)) rel = rel[..^4];
        string dst = Path.Combine(to, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
        File.WriteAllText(dst, File.ReadAllText(src).Replace("__BRIDGE_DLL__", bridgeDll).Replace("__DOTNET__", dotnet).Replace("__PROJECT__", to));
    }
}

sealed class Options
{
    public string Label = "run", Auth = "login", Policy = "allow", Model = "haiku", Claude = "claude";
    public string? Work, Cwd, Subdir, ConfigDir, KillOn, InterruptOn;
    public bool Fixture, NoBridge, NoPartial, KillParentOnly;
    public int InterruptAfterDeltas, KillDelayMs, TimeoutSeconds = 180, SendDelayMs;
    public List<string> Prompts = [], Env = [], Unset = [], Extra = [], BridgeEnv = [];
    public long BridgeTimeoutMs;

    public static Options Parse(string[] a)
    {
        var o = new Options();
        for (int i = 0; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--label": o.Label = a[++i]; break;
                case "--auth": o.Auth = a[++i]; break;
                case "--policy": o.Policy = a[++i]; break;
                case "--model": o.Model = a[++i]; break;
                case "--claude": o.Claude = a[++i]; break;
                case "--work": o.Work = a[++i]; break;
                case "--cwd": o.Cwd = a[++i]; break;
                case "--subdir": o.Subdir = a[++i]; break;
                case "--config-dir": o.ConfigDir = a[++i]; break;
                case "--interrupt-on": o.InterruptOn = a[++i]; break;
                case "--kill-on": o.KillOn = a[++i]; break;
                case "--kill-delay-ms": o.KillDelayMs = int.Parse(a[++i]); break;
                case "--kill-parent-only": o.KillParentOnly = true; break;
                case "--interrupt-after-deltas": o.InterruptAfterDeltas = int.Parse(a[++i]); break;
                case "--timeout": o.TimeoutSeconds = int.Parse(a[++i]); break;
                case "--send-delay-ms": o.SendDelayMs = int.Parse(a[++i]); break;
                case "--fixture": o.Fixture = true; break;
                case "--no-bridge": o.NoBridge = true; break;
                case "--no-partial": o.NoPartial = true; break;
                case "--prompt": o.Prompts.Add(a[++i]); break;
                case "--env": o.Env.Add(a[++i]); break;
                case "--bridge-env": o.BridgeEnv.Add(a[++i]); break;
                case "--bridge-timeout-ms": o.BridgeTimeoutMs = long.Parse(a[++i]); break;
                case "--unset": o.Unset.Add(a[++i]); break;
                case "--": o.Extra.AddRange(a[(i + 1)..]); i = a.Length; break;
                default: throw new ArgumentException("unknown option " + a[i]);
            }
        }
        return o;
    }
}
