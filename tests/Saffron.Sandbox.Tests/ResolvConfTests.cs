using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Feature 0024, AC-5 (ADR 0068, point 3): in a network run, a resolver file that is a link into the sandbox's own empty
/// <c>/run</c> is laid read-only at the path it resolves to, so names resolve. A plain file is already shown; a missing file,
/// a folder or a link elsewhere lays nothing. Never a folder.
/// </summary>
public sealed class ResolvConfTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-resolv-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Run => Path.Combine(_root, "run") + "/";

    private string Link => Path.Combine(_root, "etc", "resolv.conf");

    private string Made(string relative, string content)
    {
        string path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private void LinkTo(string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Link)!);
        File.CreateSymbolicLink(Link, target);
    }

    [Fact]
    public void A_link_into_run_is_laid_at_the_file_it_resolves_to_with_its_content()
    {
        string stub = Made("run/systemd/resolve/stub-resolv.conf", "nameserver 127.0.0.53\n");
        LinkTo("../run/systemd/resolve/stub-resolv.conf");

        ResolvConf.LaidFor(Link, Run).ShouldBe(new SandboxFile(stub, "nameserver 127.0.0.53\n"));
    }

    [Fact]
    public void A_plain_file_lays_nothing_it_is_shown_already()
    {
        Made("etc/resolv.conf", "nameserver 192.0.2.1\n");

        ResolvConf.LaidFor(Link, Run).ShouldBeNull();
    }

    [Fact]
    public void A_missing_file_lays_nothing()
    {
        ResolvConf.LaidFor(Link, Run).ShouldBeNull();
    }

    [Fact]
    public void A_link_to_a_folder_lays_nothing()
    {
        Directory.CreateDirectory(Path.Combine(_root, "run", "systemd", "resolve"));
        LinkTo(Path.Combine(_root, "run", "systemd", "resolve"));

        ResolvConf.LaidFor(Link, Run).ShouldBeNull();
    }

    [Fact]
    public void A_link_that_resolves_to_nothing_lays_nothing()
    {
        LinkTo(Path.Combine(_root, "run", "gone.conf"));

        ResolvConf.LaidFor(Link, Run).ShouldBeNull();
    }

    [Fact]
    public void A_link_to_a_file_outside_run_lays_nothing_it_is_shown_already()
    {
        string other = Made("var/resolv.conf", "nameserver 192.0.2.1\n");
        LinkTo(other);

        ResolvConf.LaidFor(Link, Run).ShouldBeNull();
    }

    [Fact]
    public void A_file_larger_than_a_resolver_file_is_lays_nothing()
    {
        Made("run/big.conf", new string('#', ResolvConf.LargestFile + 1));
        LinkTo(Path.Combine(_root, "run", "big.conf"));

        ResolvConf.LaidFor(Link, Run).ShouldBeNull();
    }

    private static readonly SandboxPolicy Ordinary = new("/w", [], [], new Dictionary<string, string>(StringComparer.Ordinal));

    [Fact]
    public void A_network_run_gains_the_resolver_file()
    {
        string stub = Made("run/stub.conf", "nameserver 127.0.0.53\n");
        LinkTo(stub);

        ResolvConf.WithResolver(Ordinary with { Network = true }, Link, Run).Files.ShouldBe([new SandboxFile(stub, "nameserver 127.0.0.53\n")]);
    }

    [Fact]
    public void An_ordinary_run_never_gains_it()
    {
        LinkTo(Made("run/stub.conf", "nameserver 127.0.0.53\n"));

        ResolvConf.WithResolver(Ordinary, Link, Run).Files.ShouldBeEmpty();
    }
}
