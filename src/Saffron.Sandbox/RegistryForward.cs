using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Saffron.Core.Commands;
using Saffron.Core.Commands.Registry;

namespace Saffron.Sandbox;

/// <summary>What the forwarder starts: the command's environment, Saffron's shell and its arguments.</summary>
public sealed record ForwardRequest(IReadOnlyList<KeyValuePair<string, string>> Environment, string Program, IReadOnlyList<string> Arguments);

/// <summary>
/// Feature 0025, AC-6 (ADR 0068, point 5): the second small mode of Saffron's own binary, beside <see cref="ScopedExec"/>. The
/// sandbox starts it first, inside the command's own namespaces, in place of the shell. It listens on
/// <c>127.0.0.1:</c><see cref="RegistrySandbox.Port"/> in the command's own network (bwrap brings loopback up), starts Saffron's
/// shell with the command's environment, forwards each connection to the run's proxy socket at
/// <see cref="SocketInSandbox"/>, and exits with the shell's exit code. It is checked at the very top of the
/// head's <c>Main</c>; its argument check is strict and pure (<see cref="Parse"/>); it runs no other code of the app, holds
/// nothing the command does not, and starts nothing but <see cref="CommandRunner.Shell"/>. Bytes pass through unread.
/// </summary>
public static class RegistryForward
{
    /// <summary>The first argument that asks for this mode.</summary>
    public const string Mark = "--saffron-forward";

    /// <summary>Where the run's proxy socket is bound in the sandbox, under its own empty <c>/run</c>.</summary>
    public const string SocketInSandbox = "/run/saffron/registry.sock";

    /// <summary>The exit code when the mode refuses or cannot start: a shell's "found but could not run".</summary>
    public const int Refused = 126;

    /// <summary>How every line the mode writes begins: the sandbox reads it as its own failure, never the command's.</summary>
    public const string Line = "saffron: forward: ";

    /// <summary>The most variables the command's environment may carry.</summary>
    private const int MostVariables = 4096;

    private const string Separator = "--";

    /// <summary>Whether <paramref name="args"/> ask for this mode: <see cref="Mark"/> first. The app's <c>Main</c> asks before anything else.</summary>
    public static bool IsAsked(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.Count > 0 && args[0] == Mark;
    }

    /// <summary>
    /// The request in <paramref name="args"/>, or null for anything but: <see cref="Mark"/>; each variable once, as
    /// <c>NAME=VALUE</c> with a plain name; <c>--</c>; <see cref="CommandRunner.Shell"/> exactly; its arguments.
    /// </summary>
    public static ForwardRequest? Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (!IsAsked(args))
        {
            return null;
        }

        List<KeyValuePair<string, string>> environment = [];
        HashSet<string> names = new(StringComparer.Ordinal);
        int index = 1;
        for (; index < args.Count && args[index] != Separator; index++)
        {
            string entry = args[index];
            int equals = entry.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0 || !IsName(entry.AsSpan(0, equals)) || !names.Add(entry[..equals]) || names.Count > MostVariables)
            {
                return null;
            }

            environment.Add(new KeyValuePair<string, string>(entry[..equals], entry[(equals + 1)..]));
        }

        if (index + 1 >= args.Count || !string.Equals(args[index + 1], CommandRunner.Shell, StringComparison.Ordinal))
        {
            return null;
        }

        return new ForwardRequest(environment, CommandRunner.Shell, [.. args.Skip(index + 2)]);
    }

    private static bool IsName(ReadOnlySpan<char> name) =>
        name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') && name[1..].IndexOfAnyExcept(NameCharacters) < 0;

    private static readonly System.Buffers.SearchValues<char> NameCharacters =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_");

    /// <summary>
    /// Listens, starts the shell, forwards until it ends, and returns its exit code; returns <see cref="Refused"/> without starting
    /// anything, having written one line to standard error, when the arguments are refused or it cannot listen.
    /// </summary>
    public static int Run(IReadOnlyList<string> args)
    {
        try
        {
            return Serve(args);
        }
#pragma warning disable CA1031 // Review round 1, item 4: whatever fails at run time, the sandbox is told it was the forwarder, never the command.
        catch (Exception failed)
        {
            return Failed("failed at run time (" + failed.GetType().Name + ")");
        }
#pragma warning restore CA1031
    }

    private static int Serve(IReadOnlyList<string> args)
    {
        if (Parse(args) is not ForwardRequest request)
        {
            return Failed("only " + CommandRunner.Shell + " may be started, with plain variables");
        }

        Socket listener = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            listener.Bind(new IPEndPoint(IPAddress.Loopback, RegistrySandbox.Port));
            listener.Listen(RegistryLimits.Default.MostConnections);
        }
        catch (SocketException refused)
        {
            listener.Dispose();
            return Failed("could not listen (" + refused.SocketErrorCode + ")");
        }

        ProcessStartInfo info = new(request.Program) { UseShellExecute = false };
        foreach (string argument in request.Arguments)
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment.Clear();
        foreach ((string name, string value) in request.Environment)
        {
            info.Environment[name] = value;
        }

        Process command;
        try
        {
            command = Process.Start(info)!;
        }
        catch (Exception failure) when (failure is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            listener.Dispose();
            return Failed("the shell could not be started");
        }

        // The listener and every connection end with this process; nothing is waited for once the shell has ended.
        _ = AcceptAsync(listener);
        command.WaitForExit();
        return command.ExitCode;
    }

    private static async Task AcceptAsync(Socket listener)
    {
        while (true)
        {
            Socket accepted;
            try
            {
                accepted = await listener.AcceptAsync().ConfigureAwait(false);
            }
            catch (Exception ended) when (ended is SocketException or ObjectDisposedException)
            {
                return;
            }

            _ = ForwardAsync(accepted, ProxyInSandbox);
        }
    }

    private static readonly UnixDomainSocketEndPoint ProxyInSandbox = new(SocketInSandbox);

    /// <summary>One connection to the run's proxy socket at <paramref name="proxyAt"/>, bytes copied both ways until both have ended.</summary>
    internal static async Task ForwardAsync(Socket accepted, EndPoint proxyAt)
    {
        ArgumentNullException.ThrowIfNull(accepted);
        using (accepted)
        using (Socket proxy = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
        {
            try
            {
                await proxy.ConnectAsync(proxyAt).ConfigureAwait(false);
                // Review round 1, item 3: one side's end is passed on as a half-close; the connection ends when both ways have.
                // The proxy's idle timeout and the run's end close it from the other side.
                await Task.WhenAll(CopyAsync(accepted, proxy), CopyAsync(proxy, accepted)).ConfigureAwait(false);
            }
            catch (Exception ended) when (ended is SocketException or ObjectDisposedException or IOException)
            {
                // Either side went away: both close.
            }
        }
    }

    private static async Task CopyAsync(Socket from, Socket to)
    {
        byte[] buffer = new byte[16 * 1024];
        try
        {
            int read;
            while ((read = await from.ReceiveAsync(buffer).ConfigureAwait(false)) > 0)
            {
                await to.SendAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
            }

            to.Shutdown(SocketShutdown.Send);
        }
        catch (Exception ended) when (ended is SocketException or ObjectDisposedException)
        {
            // A side failed: both close, so the other copy ends too.
            from.Dispose();
            to.Dispose();
        }
    }

    private static int Failed(string why)
    {
        // The one place this mode writes: there is no log, and the run's standard error is where the sandbox looks.
        using Stream error = Console.OpenStandardError();
        error.Write(Encoding.UTF8.GetBytes(Line + why + "\n"));
        return Refused;
    }
}

/// <summary>
/// How the sandbox starts Saffron's own binary in <see cref="RegistryForward"/>'s mode (feature 0025, AC-6): the program (the
/// runtime's host for a framework-dependent build, so no <c>DOTNET_ROOT</c> reaches the command; a self-contained build's own),
/// what goes before the mark (the app's assembly), the folders and files it loads, which are shown read-only at their own paths,
/// and its own environment (diagnostics off; the command's environment is passed as arguments). Built once, by the composition
/// root, from this process.
/// </summary>
public sealed record RegistryForwarder(string Program, IReadOnlyList<string> LeadingArguments, IReadOnlyList<string> Shown)
{
    private const string Host = "dotnet";
    private const string HostFolder = "host";

    /// <summary>No diagnostics port, dump or trace in the forwarder (as in the scoped mode, reviewer R2-4).</summary>
    public IReadOnlyDictionary<string, string> Environment { get; } = new Dictionary<string, string>(StringComparer.Ordinal) { ["DOTNET_EnableDiagnostics"] = "0" };

    /// <summary>
    /// Whether any of <see cref="Shown"/> is, or lies inside, one of <paramref name="writable"/> (as given, or through its links):
    /// the forwarder is then not started, as the scoped mode is not (<c>scope_wrapper_writable</c>).
    /// </summary>
    public bool LoadsFromAny(IReadOnlyList<string> writable)
    {
        ArgumentNullException.ThrowIfNull(writable);
        List<string> folders = [.. writable.SelectMany(ScopeWrapper.Forms)];
        return Shown.SelectMany(ScopeWrapper.Forms).Any(loaded => folders.Any(folder => BwrapArguments.IsInside(loaded, folder)));
    }

    /// <summary>
    /// The forwarder for the process at <paramref name="processPath"/> whose entry assembly is <paramref name="entryAssembly"/>, on
    /// the runtime in <paramref name="runtimeDirectory"/>, shown with <paramref name="appFiles"/> (<see cref="AppFilesOf"/>) and
    /// never its whole folder (infosec L-3); null without a process path, without those files, or under the host without an assembly.
    /// </summary>
    public static RegistryForwarder? ForThisProcess(string? processPath, string? entryAssembly, string? runtimeDirectory, IReadOnlyList<string>? appFiles)
    {
        if (string.IsNullOrEmpty(processPath) || string.IsNullOrEmpty(entryAssembly) || appFiles is null || appFiles.Count == 0)
        {
            return null;
        }

        string runtime = (runtimeDirectory ?? string.Empty).TrimEnd('/');
        string[] steps = runtime.Split('/');
        if (steps.Length > 3 && steps[^3] == "shared" && steps[^2] == "Microsoft.NETCore.App")
        {
            string root = string.Join('/', steps[..^3]);
            return new RegistryForwarder(
                Path.Combine(root, Host), [entryAssembly],
                [.. appFiles.Concat([Path.Combine(root, Host), Path.Combine(root, HostFolder), runtime]).Distinct(StringComparer.Ordinal)]);
        }

        // Self-contained: the app's own program loads its runtime from its own folder, whose files its manifest lists.
        return Path.GetFileNameWithoutExtension(processPath) == Host
            ? null
            : new RegistryForwarder(processPath, [], [.. new[] { processPath }.Concat(appFiles).Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// Infosec L-3: the files the app at <paramref name="entryAssembly"/> loads, and nothing else of its folder: the assembly, its
    /// <c>.deps.json</c> and <c>.runtimeconfig.json</c>, and every asset its manifest lists (runtime, native, resource and
    /// runtime-specific) that is there. Null when the manifest is missing or cannot be read, and the forwarder is then not offered.
    /// </summary>
    public static IReadOnlyList<string>? AppFilesOf(string? entryAssembly)
    {
        if (string.IsNullOrEmpty(entryAssembly) || Path.GetDirectoryName(entryAssembly) is not string folder)
        {
            return null;
        }

        string stem = Path.Combine(folder, Path.GetFileNameWithoutExtension(entryAssembly));
        string manifest = stem + ".deps.json";
        List<string> assets;
        try
        {
            using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(manifest));
            if (!document.RootElement.TryGetProperty("targets", out System.Text.Json.JsonElement targets) || targets.ValueKind != System.Text.Json.JsonValueKind.Object)
            {
                return null;
            }

            assets = [.. targets.EnumerateObject().SelectMany(target => target.Value.ValueKind == System.Text.Json.JsonValueKind.Object ? target.Value.EnumerateObject() : [])
                .SelectMany(library => AssetsOf(library.Value))];
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }

        // Review round 2, item 5: a name that is rooted or climbs out is not one the SDK writes; the manifest is not trusted.
        if (assets.Any(asset => Path.IsPathRooted(asset) || asset.Split('/').Contains("..")))
        {
            return null;
        }

        List<string> files = [.. new[] { entryAssembly, manifest, stem + ".runtimeconfig.json" }.Concat(assets.Select(asset => Path.Combine(folder, asset)))
            .Distinct(StringComparer.Ordinal).Where(File.Exists)];

        // Infosec R2-2: each file where it really is; one that lies, or links, outside the app's folder means no forwarder.
        string inside = Path.GetFullPath(folder);
        return files.All(file => BwrapArguments.IsInside(Resolved(file), inside)) ? files : null;
    }

    /// <summary>Where <paramref name="file"/> really is: its full path, or the final target of its link.</summary>
    private static string Resolved(string file)
    {
        string full = Path.GetFullPath(file);
        try
        {
            return new FileInfo(full).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? full;
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    /// <summary>Where each asset of one library of the manifest lies in the app's folder, as the SDK copies it there.</summary>
    private static IEnumerable<string> AssetsOf(System.Text.Json.JsonElement library)
    {
        if (library.ValueKind != System.Text.Json.JsonValueKind.Object)
        {
            yield break;
        }

        foreach (string kind in (string[])["runtime", "native"])
        {
            if (library.TryGetProperty(kind, out System.Text.Json.JsonElement listed) && listed.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                foreach (System.Text.Json.JsonProperty asset in listed.EnumerateObject())
                {
                    yield return Path.GetFileName(asset.Name);
                }
            }
        }

        if (library.TryGetProperty("resources", out System.Text.Json.JsonElement resources) && resources.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            foreach (System.Text.Json.JsonProperty asset in resources.EnumerateObject())
            {
                if (asset.Value.ValueKind == System.Text.Json.JsonValueKind.Object && asset.Value.TryGetProperty("locale", out System.Text.Json.JsonElement locale)
                    && locale.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    yield return Path.Combine(locale.GetString()!, Path.GetFileName(asset.Name));
                }
            }
        }

        // A build for no one runtime keeps runtime-specific assets at the path the manifest gives.
        if (library.TryGetProperty("runtimeTargets", out System.Text.Json.JsonElement targeted) && targeted.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            foreach (System.Text.Json.JsonProperty asset in targeted.EnumerateObject())
            {
                yield return asset.Name;
            }
        }
    }

}

/// <summary>A run's registry proxy as the sandbox mounts it (feature 0025, AC-6): its socket on the host, and the forwarder that reaches it.</summary>
public sealed record RegistryMount(string Socket, RegistryForwarder Forwarder);
