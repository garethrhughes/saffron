using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Commands.Registry;

/// <summary>
/// Feature 0025, AC-6 and AC-7 (ADR 0068, point 5): where a command finds the registry proxy. The run's socket is bound
/// read-only at <see cref="SocketInSandbox"/>; the forwarder, Saffron's own binary started first in the sandbox, listens on
/// <see cref="Port"/> on loopback in the command's own network (each run has its own namespace, so the port is fixed) and
/// forwards each connection to that socket. The proxy variables point every tool at it.
/// </summary>
public static class RegistrySandbox
{
    /// <summary>The forwarder's port on <c>127.0.0.1</c> in the command's own network namespace.</summary>
    public const int Port = 39119;

    /// <summary>Where the run's proxy socket is bound in the sandbox, under its own empty <c>/run</c>.</summary>
    public const string SocketInSandbox = "/run/saffron/registry.sock";

    /// <summary>What the proxy variables say: the forwarder, as an HTTP proxy (it takes <c>CONNECT</c> only).</summary>
    public const string ProxyAddress = "http://127.0.0.1:39119";

    /// <summary>What never goes through it: this computer's own names.</summary>
    public const string NoProxy = "localhost,127.0.0.1,::1";

    /// <summary>
    /// What the self-test with registry access prints when the forwarder passed on a request the proxy should have refused: the
    /// proxy let something through (infosec round 2, Info). The sandbox's script writes it; the runner reads it.
    /// </summary>
    public const string SelfTestRefusalFailed = "FAIL:registry-refusal";

    /// <summary>
    /// The proxy variables (AC-7): both spellings tools read, and npm's own. Set after the policy's own, so a project file
    /// cannot change them; the command line can, which is harmless, as nothing but the forwarder has a network.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Variables { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["HTTPS_PROXY"] = ProxyAddress,
        ["https_proxy"] = ProxyAddress,
        ["HTTP_PROXY"] = ProxyAddress,
        ["http_proxy"] = ProxyAddress,
        ["NO_PROXY"] = NoProxy,
        ["no_proxy"] = NoProxy,
        ["npm_config_proxy"] = ProxyAddress,
        ["npm_config_https_proxy"] = ProxyAddress,
    };

    /// <summary><paramref name="policy"/> with the run's socket and the proxy variables.</summary>
    public static SandboxPolicy WithProxy(SandboxPolicy policy, string socket)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentException.ThrowIfNullOrEmpty(socket);
        Dictionary<string, string> environment = new(policy.Environment, StringComparer.Ordinal);
        foreach ((string name, string value) in Variables)
        {
            environment[name] = value;
        }

        return policy with { RegistrySocket = socket, Environment = environment };
    }
}

/// <summary>Why a run could not reach registries (<see cref="ICommandSandbox.RegistryRefusal"/>): a short code for the log.</summary>
public static class RegistryRefusals
{
    /// <summary>This sandbox has no forwarder.</summary>
    public const string Unsupported = "registry_unsupported";

    /// <summary>Saffron's own binary could not be found to start as the forwarder.</summary>
    public const string ForwarderMissing = "forwarder_missing";

    /// <summary>The forwarder's files lie in a folder a command may write (a dev build in its own project), as for the scoped mode.</summary>
    public const string ForwarderWritable = "forwarder_writable";

    /// <summary>The forwarder's files lie in, or hold, a folder no command may see.</summary>
    public const string ForwarderDenied = "forwarder_denied";

    /// <summary>The run's socket could not be made in Saffron's run folder.</summary>
    public const string SocketFailed = "socket_failed";

    /// <summary>The self-test with registry access failed: the forwarder cannot serve here (review round 1, item 4).</summary>
    public const string ForwarderFailed = "forwarder_failed";

    /// <summary>The self-test with registry access found the proxy let a request through it should have refused.</summary>
    public const string ProxyFailed = "proxy_failed";

    /// <summary>The self-test with registry access has not passed yet for this session, so the run is not given a proxy.</summary>
    public const string Unchecked = "registries_unchecked";
}

/// <summary>
/// Feature 0025, AC-2: where each run's proxy socket is made (Saffron's own 0700 run folder, beside the hub's socket), and how the
/// proxy reaches the internet. One per app; each run's socket has a random name, and is removed when the run ends.
/// </summary>
public sealed class RegistryRoutes(string socketFolder, IRegistryNetwork network, TimeProvider time)
{
    /// <summary>The longest socket path the kernel takes (<c>sun_path</c>, less its terminating zero).</summary>
    private const int LongestSocketPath = 107;

    public string SocketFolder { get; } = socketFolder;

    /// <summary>
    /// Infosec I-4: removes the proxy sockets a previous run of Saffron left behind (a crash, a kill). Called at start, once the
    /// data folder's lock is held, so no other Saffron of this install is serving them. Anything else in the folder is left.
    /// </summary>
    public void SweepStale()
    {
        if (!Directory.Exists(SocketFolder))
        {
            return;
        }

        foreach (string stale in Directory.EnumerateFiles(SocketFolder, "registry-*.sock"))
        {
            try
            {
                File.Delete(stale);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // Left for the next start.
            }
        }
    }

    /// <summary>A proxy for one run on a new socket in <see cref="SocketFolder"/>; throws when it cannot be made.</summary>
    internal RegistryProxy Open(IReadOnlyList<string> registries, IReadOnlyList<string> namedHosts, ILogger logger)
    {
        PrivateFiles.CreateDirectory(SocketFolder);
        string path = Path.Combine(SocketFolder, "registry-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)) + ".sock");
        if (System.Text.Encoding.UTF8.GetByteCount(path) > LongestSocketPath)
        {
            throw new IOException("The run folder's path is too long for a socket's address.");
        }

        return RegistryProxy.Listen(path, new RegistryList(registries), network, time, logger, namedHosts: namedHosts);
    }
}
