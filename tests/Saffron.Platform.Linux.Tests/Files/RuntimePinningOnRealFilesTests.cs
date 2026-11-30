using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Platform.Linux.Files;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Files;

/// <summary>
/// The adapter's pinning checks on real files, with the real statx reader and real <c>chmod</c> (feature 0002,
/// AC-2 and AC-3): a link in a bin folder to a versioned file, as the CLI's installer lays it out. No process is
/// ever started: the launcher here fails the test if asked.
/// </summary>
public sealed class RuntimePinningOnRealFilesTests : IDisposable
{
    private const UnixFileMode Mode755 = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    /// <summary>
    /// Under the test's own output folder, not the temp folder: every folder above the chain is checked (infosec F8),
    /// and the temp folder is writable by everyone.
    /// </summary>
    private readonly string _root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "saffron-pin-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly string _bin;
    private readonly string _versions;
    private readonly string _found;
    private readonly string _target;
    private readonly StatxFileIdentityReader _reader = new();

    public RuntimePinningOnRealFilesTests()
    {
        _bin = Directory.CreateDirectory(Path.Combine(_root, "bin")).FullName;
        _versions = Directory.CreateDirectory(Path.Combine(_root, "versions")).FullName;
        File.SetUnixFileMode(_bin, Mode755);
        File.SetUnixFileMode(_versions, Mode755);
        _target = Path.Combine(_versions, "9.9.9");
        File.WriteAllBytes(_target, [0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1, 1, 0]);
        File.SetUnixFileMode(_target, Mode755);
        _found = Path.Combine(_bin, "claude");
        File.CreateSymbolicLink(_found, "../versions/9.9.9");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void An_unchanged_install_passes_the_check()
    {
        Provider().CheckRuntime(Pin()).ShouldBeNull();
    }

    [Fact]
    public void Other_write_on_the_folder_holding_the_target_is_refused()
    {
        RuntimePin pin = Pin();
        File.SetUnixFileMode(_versions, Mode755 | UnixFileMode.OtherWrite);

        Provider().CheckRuntime(pin).ShouldBe("refused_mode");
    }

    /// <summary>Infosec F8: a folder above the chain that others can write is refused, on real folders.</summary>
    [Fact]
    public void Other_write_on_a_folder_above_the_chain_is_refused()
    {
        RuntimePin pin = Pin();
        File.SetUnixFileMode(_root, Mode755 | UnixFileMode.OtherWrite);

        Provider().CheckRuntime(pin).ShouldBe("refused_mode");
    }

    [Fact]
    public void Other_write_on_the_target_is_refused()
    {
        RuntimePin pin = Pin();
        File.SetUnixFileMode(_target, Mode755 | UnixFileMode.OtherWrite);

        Provider().CheckRuntime(pin).ShouldBe("refused_mode");
    }

    [Fact]
    public void Group_write_is_refused_unless_the_files_group_is_the_users_private_group()
    {
        RuntimePin pin = Pin();
        File.SetUnixFileMode(_versions, Mode755 | UnixFileMode.GroupWrite);
        bool privateGroup = _reader.IsPrivateGroup(_reader.Read(_versions)!.GroupId);

        Provider().CheckRuntime(pin).ShouldBe(privateGroup ? null : "refused_mode");
    }

    [Fact]
    public void Rewriting_the_target_is_a_change()
    {
        RuntimePin pin = Pin();
        File.AppendAllText(_target, "more");

        Provider().CheckRuntime(pin).ShouldBe("runtime_changed");
    }

    /// <summary>
    /// Infosec F7: a rewrite in place that keeps the size and puts the modification time back is seen by the
    /// status-change time, which the kernel moves on every write and no user call can set.
    /// </summary>
    [Fact]
    public void Rewriting_the_target_in_place_with_its_size_and_modification_time_kept_is_a_change()
    {
        RuntimePin pin = Pin();
        DateTime modified = File.GetLastWriteTimeUtc(_target);
        Thread.Sleep(20);
        byte[] bytes = File.ReadAllBytes(_target);
        bytes[^1] ^= 1;
        File.WriteAllBytes(_target, bytes);
        File.SetLastWriteTimeUtc(_target, modified);
        FileIdentity after = _reader.Read(_target).ShouldNotBeNull();
        (after.Size, after.ModifiedUnixMs, after.Inode).ShouldBe((pin.Size, pin.ModifiedUnixMs, pin.Inode));

        Provider().CheckRuntime(pin).ShouldBe("runtime_changed");
    }

    [Fact]
    public void Re_pointing_the_link_to_a_new_version_and_leaving_the_old_one_is_a_change()
    {
        RuntimePin pin = Pin();
        string newer = Path.Combine(_versions, "10.0.0");
        File.Copy(_target, newer);
        File.Delete(_found);
        File.CreateSymbolicLink(_found, "../versions/10.0.0");

        Provider().CheckRuntime(pin).ShouldBe("runtime_changed");
        File.Exists(_target).ShouldBeTrue();
    }

    [Fact]
    public async Task Resolving_refuses_an_other_writable_folder_before_starting_anything()
    {
        File.SetUnixFileMode(_bin, Mode755 | UnixFileMode.OtherWrite);

        RuntimeResolution resolution = await Provider().ResolveRuntimeAsync(TestContext.Current.CancellationToken);

        resolution.RefusedCode.ShouldBe("refused_mode");
        resolution.FoundPath.ShouldBe(_found);
    }

    [Fact]
    public async Task Resolving_refuses_a_script_before_starting_anything()
    {
        File.WriteAllText(_target, "#!/bin/sh\necho 9.9.9\n");

        RuntimeResolution resolution = await Provider().ResolveRuntimeAsync(TestContext.Current.CancellationToken);

        resolution.ShouldBe(new RuntimeResolution(null, "refused_script", _found, _target, null));
    }

    private RuntimePin Pin()
    {
        FileIdentity identity = _reader.Read(_target).ShouldNotBeNull();
        return new RuntimePin(_found, _target, identity.Device, identity.Inode, identity.Size, identity.ModifiedUnixMs, "9.9.9", 0, identity.ChangedUnixMs);
    }

    private ClaudeCodeProvider Provider() => new(
        new ClaudeCodeOptions
        {
            PassThroughEnvironment = new Dictionary<string, string>(),
            ProbeStateDirectory = Path.Combine(_root, "probe"),
            PreflightDirectory = Path.Combine(_root, "preflight"),
            FindExecutable = (_, _) => _found,
        },
        new NoProcesses(), _reader, TimeProvider.System, NullLogger<ClaudeCodeProvider>.Instance);

    private sealed class NoProcesses : IProcessLauncher
    {
        public IChildProcess Start(ProcessStart start) => throw new InvalidOperationException("No process may be started by these checks.");
    }
}
