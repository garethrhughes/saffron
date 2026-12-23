using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace V6;

/// <summary>V6 (c) and (d). Prints what happened, one line each; "servers" is the folder of the fake servers.</summary>
internal static partial class Program
{
    private const long Cap = 4 * 1024 * 1024;
    private static readonly HttpClient Plain = new();
    private static string _servers = "";

    [LibraryImport("libc", EntryPoint = "kill")]
    private static partial int Kill(int pid, int signal);

    private static async Task Main(string[] args)
    {
        _servers = args[0];
        if (args.Length > 1)
        {
            await MemoryAsync(args[1]); // One case in a process of its own, so that its peak is its own.
            return;
        }

        foreach (Func<Task> part in new Func<Task>[] { StdioAsync, HttpAsync, SignInAsync })
        {
            Console.WriteLine("== " + part.Method.Name);
            await part();
        }
    }

    private static void Say(string what, object? value) => Console.WriteLine($"   {what}: {value}");

    private static async Task<string> TryAsync(Func<Task<string>> what)
    {
        long start = Stopwatch.GetTimestamp();
        string result;
        try
        {
            result = await what();
        }
        catch (Exception problem)
        {
            result = $"{problem.GetType().Name} \"{problem.Message[..Math.Min(170, problem.Message.Length)]}\"" + (problem.InnerException is { } inner ? $" <- {inner.GetType().Name} \"{inner.Message[..Math.Min(90, inner.Message.Length)]}\"" : "");
        }

        return $"{result} [{Stopwatch.GetElapsedTime(start).TotalSeconds:F1} s]";
    }

    // ---- (c) stdio ----

    private sealed record Child(Process Process, McpClient Client) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            _ = Kill(-Process.Id, 9);
            await Process.WaitForExitAsync();
            Process.Dispose();
        }
    }

    private static Process Start(string mode, bool drain, bool endless = false)
    {
        // The process is Saffron's own: its session (setsid), its environment from nothing, its folder. The library gets two streams.
        ProcessStartInfo start = new("/usr/bin/setsid", ["/usr/bin/python3", "-I", Path.Combine(_servers, "stdio_server.py"), mode])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        start.Environment.Clear();
        start.Environment["PATH"] = "/usr/bin:/bin";
        if (endless)
        {
            start.Environment["ENDLESS"] = "1";
        }

        Process process = Process.Start(start)!;
        if (drain)
        {
            _ = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        }

        return process;
    }

    private static async Task<Child> ConnectAsync(string mode = "new", bool drain = true, bool cap = true, bool endless = false, McpClientOptions? options = null)
    {
        Process process = Start(mode, drain, endless);
        Stream output = process.StandardOutput.BaseStream;
        return new Child(process, await McpClient.CreateAsync(new StreamClientTransport(process.StandardInput.BaseStream, cap ? new CappedStream(output, Cap, events: false) : output), options));
    }

    private static async Task<string> CallAsync(McpClient client, string tool, string arguments = "{}", CancellationToken cancellationToken = default)
    {
        using JsonDocument document = JsonDocument.Parse(arguments);
        CallToolResult result = await client.CallToolAsync(
            new CallToolRequestParams { Name = tool, Arguments = document.RootElement.EnumerateObject().ToDictionary(item => item.Name, item => item.Value.Clone()) }, cancellationToken);
        string text = string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text));
        return text.Length > 700 ? $"{text.Length} characters" : text;
    }

    private static async Task StdioAsync()
    {
        await using (Child child = await ConnectAsync())
        {
            Say("protocol", child.Client.NegotiatedProtocolVersion);
            Say("the server's environment, folder and group (its own)", await CallAsync(child.Client, "env"));
            ListToolsResult page = await child.Client.ListToolsAsync(new ListToolsRequestParams());
            Say("a tool's schema and _meta as sent", page.Tools[0].InputSchema.GetRawText() + " " + page.Tools[0].Meta?.ToJsonString());
            Say("requests from the server, with no handler given", await CallAsync(child.Client, "asks"));
            Say("a result that asks for input", await TryAsync(() => CallAsync(child.Client, "input_required")));
            Say("lines that are not JSON", await TryAsync(() => CallAsync(child.Client, "garbage")));
            string[] many = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => CallAsync(child.Client, "env")));
            Say("50 calls at once on one client, all answered", many.Length);
            using CancellationTokenSource cancel = new();
            Task<string> never = TryAsync(() => CallAsync(child.Client, "never", cancellationToken: cancel.Token));
            await CallAsync(child.Client, "env"); // the server reads in order: "never" has arrived
            await cancel.CancelAsync();
            Say("a cancelled call", await never);
            Say("what the server had been sent", await CallAsync(child.Client, "seen"));
            int grandchild = int.Parse(await CallAsync(child.Client, "child"), System.Globalization.CultureInfo.InvariantCulture);
            await child.Client.DisposeAsync();
            Say("after the client is disposed, the server has ended", child.Process.HasExited);
            _ = Kill(-child.Process.Id, 9);
            await child.Process.WaitForExitAsync();
            string stat = File.Exists($"/proc/{grandchild}/stat") ? File.ReadAllText($"/proc/{grandchild}/stat") : "gone";
            Say("after Saffron ends the group, the server's own child is", stat == "gone" || stat.Contains(") Z ", StringComparison.Ordinal) ? "gone" : stat);
        }

        foreach (string mode in new[] { "old", "silent" })
        {
            Say($"connecting to a server of 2025-06-18 ({mode})", await TryAsync(async () =>
            {
                await using Child child = await ConnectAsync(mode);
                return child.Client.NegotiatedProtocolVersion + " " + await CallAsync(child.Client, "seen") + " " + (mode == "old" ? await CallAsync(child.Client, "asks") : "");
            }));
        }

        Say("the same silent server with DiscoverProbeTimeout 1 s", await TryAsync(async () =>
        {
            await using Child child = await ConnectAsync("silent", options: new McpClientOptions { DiscoverProbeTimeout = TimeSpan.FromSeconds(1) });
            return child.Client.NegotiatedProtocolVersion ?? "";
        }));
        foreach (bool cap in new[] { false, true })
        {
            await using Child child = await ConnectAsync(cap: cap);
            Say(cap ? "a line of 200 MB, capped at 4 MB" : "a line of 200 MB, nothing capped", await TryAsync(() => CallAsync(child.Client, "big", "{\"mb\":200}")));
            Say("   memory held at the most so far, MB", Process.GetCurrentProcess().PeakWorkingSet64 / 1_000_000);
            Say("   the next call", await TryAsync(() => CallAsync(child.Client, "env").WaitAsync(TimeSpan.FromSeconds(3))));
        }

        await using (Child child = await ConnectAsync())
        {
            Say("300,000 notifications of 1 KB", await TryAsync(() => CallAsync(child.Client, "flood", "{\"n\":300000}")));
            Say("   memory now, MB", Process.GetCurrentProcess().WorkingSet64 / 1_000_000);
            Say("the server ends in the middle of a call", await TryAsync(() => CallAsync(child.Client, "die")));
        }

        await using (Child child = await ConnectAsync(endless: true))
        {
            using CancellationTokenSource limit = new(TimeSpan.FromSeconds(2));
            Say("ListToolsAsync() with pages that never end, stopped after 2 s", await TryAsync(async () => (await child.Client.ListToolsAsync(cancellationToken: limit.Token)).Count.ToString()));
            int pages = 0;
            ListToolsRequestParams next = new();
            for (; pages < 10; pages++)
            {
                next.Cursor = (await child.Client.ListToolsAsync(next)).NextCursor;
            }

            Say("page by page, stopped by the caller after", pages);
        }

        await using (Child child = await ConnectAsync(drain: false))
        {
            Say("1 MB of error output that nobody reads", await TryAsync(() => CallAsync(child.Client, "stderr").WaitAsync(TimeSpan.FromSeconds(3))));
        }
    }

    private static async Task MemoryAsync(string which)
    {
        await using Child child = await ConnectAsync(cap: which != "open");
        string result = await TryAsync(() => which switch
        {
            "none" => CallAsync(child.Client, "env"),
            "flood" => CallAsync(child.Client, "flood", "{\"n\":300000}"),
            _ => CallAsync(child.Client, "big", "{\"mb\":200}"),
        });
        using Process self = Process.GetCurrentProcess();
        Console.WriteLine($"   {which}: peak {self.PeakWorkingSet64 / 1_000_000} MB, {result[..Math.Min(90, result.Length)]}");
    }

    // ---- (d) http ----

    private static async Task<(Process Process, Uri Base)> ServeAsync()
    {
        ProcessStartInfo start = new("/usr/bin/python3", ["-I", Path.Combine(_servers, "http_server.py")]) { RedirectStandardInput = true, RedirectStandardOutput = true };
        Process process = Process.Start(start)!;
        return (process, new Uri($"http://127.0.0.1:{await process.StandardOutput.ReadLineAsync()}"));
    }

    private static async Task<string> LogAsync(Uri server, string field)
    {
        using JsonDocument log = JsonDocument.Parse(await Plain.GetStringAsync(new Uri(server, "/log")));
        return string.Join(", ", log.RootElement.EnumerateArray().Select(entry => field.Length > 0 && entry.TryGetProperty(field, out JsonElement value) ? value.ToString() : entry.GetRawText()));
    }

    private static Task<string> SetAsync(Uri server, string what) => Plain.GetStringAsync(new Uri(server, what));

    private static async Task HttpAsync()
    {
        (Process first, Uri a) = await ServeAsync();
        (Process second, Uri b) = await ServeAsync();
        Uri endpoint = new(a, "/open");
        HttpClientTransportOptions options = new() { Endpoint = endpoint, TransportMode = HttpTransportMode.StreamableHttp, AdditionalHeaders = new Dictionary<string, string> { ["X-Api-Key"] = "test-key" } };
        using HttpClient guarded = new(new GuardHandler(endpoint, Cap));
        Task<McpClient> OpenAsync(HttpClient http, HttpClientTransportOptions with) => McpClient.CreateAsync(new HttpClientTransport(with, http));

        await using (McpClient client = await OpenAsync(guarded, options))
        {
            Say("a call with a key", await CallAsync(client, "echo") + "; the server got the key: " + await LogAsync(a, "key"));
            Say("a JSON answer of 300 MB, capped at 4 MB", await TryAsync(() => CallAsync(client, "bigjson")));
            Say("one event of 300 MB, capped at 4 MB", await TryAsync(() => CallAsync(client, "bigsse")));
            await LogAsync(a, "");
            using CancellationTokenSource cancel = new(TimeSpan.FromSeconds(0.5));
            Say("a cancelled call", await TryAsync(() => CallAsync(client, "wait", cancellationToken: cancel.Token)));
            await Task.Delay(500);
            Say("   the server saw", await LogAsync(a, "path"));
            await SetAsync(a, "/set?redirect=" + Uri.EscapeDataString(new Uri(b, "/open").AbsoluteUri));
            Say("a redirect to another address, guarded", await TryAsync(() => CallAsync(client, "echo")) + "; the other one got: \"" + await LogAsync(b, "key") + "\"");
        }

        using HttpClient usual = new();
        Say("the same with an HttpClient of the usual settings", await TryAsync(async () =>
        {
            await using McpClient client = await OpenAsync(usual, options);
            return await CallAsync(client, "echo");
        }) + "; the other one got the key: " + await LogAsync(b, "key"));
        Uri outside = new("http://192.0.2.1/mcp");
        using HttpClient guardedOutside = new(new GuardHandler(outside, Cap));
        Say("http to another computer", await TryAsync(async () => (await OpenAsync(guardedOutside, new HttpClientTransportOptions { Endpoint = outside, TransportMode = HttpTransportMode.StreamableHttp })).ToString()!));
        Say("a server elsewhere that names an address on this computer is let through", GuardHandler.Allowed(new Uri("https://example.com/mcp"), a));
        first.Kill();
        second.Kill();
    }

    // ---- (d) sign-in ----

    private sealed record Attempt(string Result, int Refused, Uri? Page, Uri Address);

    /// <summary>One connection with sign-in. <paramref name="browser"/> is what the user's browser does with the page; null: no sign-in may start.</summary>
    private static async Task<Attempt> SignInOnceAsync(Uri endpoint, ITokenCache store, Func<Uri, Uri, Task>? browser, bool checkState = true, TimeSpan? wait = null, TimeSpan? initialization = null, bool guard = true, CancellationToken cancel = default)
    {
        using Callback callback = new();
        Uri? page = null;
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(wait ?? TimeSpan.FromSeconds(10));
        HttpClientTransportOptions options = new()
        {
            Endpoint = endpoint,
            TransportMode = HttpTransportMode.StreamableHttp,
            OAuth = new ClientOAuthOptions
            {
                RedirectUri = callback.Address,
                TokenCache = store,
                DynamicClientRegistration = new DynamicClientRegistrationOptions { ClientName = "V6 spike" },
                AuthorizationCallbackHandler = async (context, token) =>
                {
                    page = context.AuthorizationUri;
                    if (browser is null)
                    {
                        return null;
                    }

                    if (!GuardHandler.Allowed(endpoint, page))
                    {
                        throw new InvalidOperationException("sign_in_page_not_https");
                    }

                    Task opened = browser(page, callback.Address);
                    AuthorizationResult? answer = await callback.WaitAsync(checkState ? Callback.Query(page.Query)["state"] : null, token);
                    await opened;
                    return answer;
                },
            },
        };
        using HttpClient http = guard ? new HttpClient(new GuardHandler(endpoint, Cap)) : new HttpClient();
        string result = await TryAsync(async () =>
        {
            await using McpClient client = await McpClient.CreateAsync(new HttpClientTransport(options, http), new McpClientOptions { InitializationTimeout = initialization ?? TimeSpan.FromMinutes(6) }, cancellationToken: limit.Token);
            return await CallAsync(client, "echo", cancellationToken: limit.Token);
        });
        return new Attempt(result, callback.Refused, page, callback.Address);
    }

    private static async Task<string> GetAsync(Uri address)
    {
        using HttpResponseMessage response = await Plain.GetAsync(address);
        return ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task SignInAsync()
    {
        (Process first, Uri a) = await ServeAsync();
        (Process second, Uri b) = await ServeAsync();
        Uri endpoint = new(a, "/mcp");
        Dictionary<string, TokenContainer> kept = [];
        Store store = new(kept, endpoint);
        static async Task YesAsync(Uri page, Uri back) => await GetAsync(page);

        Attempt attempt = await SignInOnceAsync(endpoint, store, YesAsync);
        Say("sign-in", attempt.Result);
        Say("   the page asked for", string.Join(" ", Callback.Query(attempt.Page!.Query).Select(item => item.Key + (item.Key is "code_challenge_method" or "resource" ? "=" + item.Value : ""))));
        Say("   requests", await LogAsync(a, "path"));
        Say("   kept", $"{string.Join(",", kept.Keys)}: access, refresh {kept.Values.First().RefreshToken is not null}, client id {kept.Values.First().ClientId is not null}, given by {kept.Values.First().AuthorizationServer}");
        Say("   the port afterwards", await TryAsync(async () => { using TcpClient probe = new(); await probe.ConnectAsync(attempt.Address.Host, attempt.Address.Port); return "open"; }));

        Say("again with the store, as after a restart; no sign-in allowed", (await SignInOnceAsync(endpoint, store, null)).Result + " requests: " + await LogAsync(a, "path"));

        await SetAsync(a, "/expire");
        string before = kept.Values.First().RefreshToken!;
        Say("the token is no longer accepted", (await SignInOnceAsync(endpoint, store, null)).Result + " requests: " + await LogAsync(a, "path") + "; new refresh token kept: " + (before != kept.Values.First().RefreshToken));

        await SetAsync(a, "/expire");
        await SetAsync(a, "/set?refresh500=1");
        attempt = await SignInOnceAsync(endpoint, store, null);
        Say("the refresh answers 500 once; no sign-in allowed", attempt.Result + " the library wanted a sign-in: " + (attempt.Page is not null) + "; still kept: " + (kept.Values.First().RefreshToken is not null));
        await SetAsync(a, "/reset");
        await SetAsync(a, "/norefresh");
        Say("the refresh is refused; no sign-in allowed", (await SignInOnceAsync(endpoint, store, null)).Result + " requests: " + await LogAsync(a, "path"));

        Say("signing in again with the old client id and a new port", (await SignInOnceAsync(endpoint, store, YesAsync, wait: TimeSpan.FromSeconds(2))).Result);
        kept.Clear();
        Say("signing in again with the entry removed first", (await SignInOnceAsync(endpoint, store, YesAsync)).Result);

        kept.Clear();
        await LogAsync(a, "");
        Say("no entry and no sign-in allowed", (await SignInOnceAsync(endpoint, store, null)).Result + " requests: " + await LogAsync(a, "path"));
        attempt = await SignInOnceAsync(endpoint, store, async (page, back) => await GetAsync(new Uri(back + "?error=access_denied&state=" + Uri.EscapeDataString(Callback.Query(page.Query)["state"]))));
        Say("the user says no on the page", attempt.Result);

        static Func<Uri, Uri, Task> Answer(string query) => async (page, back) => await GetAsync(new Uri(back + query));
        foreach ((string name, string query) in new[] { ("a wrong state", "?code=stolen&state=wrong"), ("no state", "?code=stolen") })
        {
            kept.Clear();
            await LogAsync(a, "");
            attempt = await SignInOnceAsync(endpoint, store, Answer(query), checkState: false);
            Say(name + ", passed to the library", attempt.Result + "; asked for a token: " + (await LogAsync(a, "path")).Contains("/token", StringComparison.Ordinal) + "; kept: " + kept.Count);
        }

        attempt = await SignInOnceAsync(endpoint, store, async (page, back) =>
        {
            using TcpClient silent = new();
            await silent.ConnectAsync(back.Host, back.Port); // connects and says nothing
            await GetAsync(new Uri(back + "?code=stolen&state=wrong"));
            await GetAsync(new Uri(back, "/favicon.ico"));
            await GetAsync(page);
        });
        Say("a silent caller, a wrong state and another path first, then the real answer", attempt.Result + "; refused by the listener: " + attempt.Refused);

        kept.Clear();
        using CancellationTokenSource cancel = new();
        attempt = await SignInOnceAsync(endpoint, store, async (page, back) => await cancel.CancelAsync(), cancel: cancel.Token);
        Say("Cancel", attempt.Result + "; port afterwards: " + await TryAsync(async () => { using TcpClient probe = new(); await probe.ConnectAsync(attempt.Address.Host, attempt.Address.Port); return "open"; }));
        Say("no answer within the limit (1 s here)", (await SignInOnceAsync(endpoint, store, (page, back) => Task.CompletedTask, wait: TimeSpan.FromSeconds(1))).Result);
        Say("the user takes 3 s and InitializationTimeout is 2 s (its default is 60 s)", (await SignInOnceAsync(endpoint, store, async (page, back) => { await Task.Delay(3000); await GetAsync(page); }, initialization: TimeSpan.FromSeconds(2))).Result);

        await SetAsync(a, "/set?nopkce=1");
        Say("a sign-in service without PKCE", (await SignInOnceAsync(endpoint, store, YesAsync)).Result);
        await SetAsync(a, "/reset");
        await SetAsync(a, "/set?authorize=" + Uri.EscapeDataString("http://192.0.2.1/authorize"));
        attempt = await SignInOnceAsync(endpoint, store, YesAsync);
        Say("a sign-in page over http elsewhere: the library passed it on as " + attempt.Page?.GetLeftPart(UriPartial.Path) + "; Saffron's check", attempt.Result);
        await SetAsync(a, "/reset");
        await SetAsync(a, "/set?token=" + Uri.EscapeDataString("http://192.0.2.1/token"));
        Say("a token address over http elsewhere", (await SignInOnceAsync(endpoint, store, YesAsync)).Result);
        await SetAsync(a, "/reset");
        await SetAsync(a, "/set?resource=" + Uri.EscapeDataString("https://example.com/mcp"));
        Say("sign-in details for another server's address", (await SignInOnceAsync(endpoint, store, YesAsync)).Result);
        await SetAsync(a, "/reset");

        kept.Clear();
        await SignInOnceAsync(endpoint, store, YesAsync);
        await LogAsync(b, "");
        await SignInOnceAsync(new Uri(b, "/mcp"), store, null);
        string leaked = await LogAsync(b, "auth");
        Say("one store entry used for two servers: the second got the first one's token", leaked.Contains(kept.Values.First().AccessToken, StringComparison.Ordinal));
        await SignInOnceAsync(new Uri(b, "/mcp"), new Store(kept, new Uri(b, "/mcp")), null);
        leaked = await LogAsync(b, "auth");
        Say("an entry per server address: the second got it", leaked.Contains(kept.Values.First().AccessToken, StringComparison.Ordinal));
        first.Kill();
        second.Kill();
    }
}
