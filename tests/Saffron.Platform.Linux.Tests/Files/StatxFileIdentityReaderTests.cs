using System.Diagnostics;
using System.Globalization;
using Saffron.Core.Diagnostics;
using Saffron.Platform.Linux.Files;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Files;

/// <summary>
/// The Linux file identity reader against real files (feature 0002, section 2.4; departure X-4). Expected values
/// come from coreutils' <c>stat</c>, <c>id</c> and <c>getent</c> run on the same paths, never from this machine's names.
/// </summary>
public sealed class StatxFileIdentityReaderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-statx-").FullName;
    private readonly StatxFileIdentityReader _reader = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void It_is_supported_and_knows_the_effective_user()
    {
        _reader.IsSupported.ShouldBeTrue();
        _reader.CurrentUserId.ShouldBe(uint.Parse(Run("id", "-u"), CultureInfo.InvariantCulture));
    }

    [Fact]
    public void A_file_is_read_as_stat_sees_it()
    {
        string file = Path.Combine(_root, "program");
        File.WriteAllText(file, "twelve bytes");

        FileIdentity identity = _reader.Read(file).ShouldNotBeNull();

        identity.IsRegularFile.ShouldBeTrue();
        identity.IsDirectory.ShouldBeFalse();
        identity.IsLink.ShouldBeFalse();
        identity.Size.ShouldBe(12);
        ShouldMatchStat(identity, file);
    }

    [Fact]
    public void A_folder_is_read_as_a_folder()
    {
        FileIdentity identity = _reader.Read(_root).ShouldNotBeNull();

        identity.IsDirectory.ShouldBeTrue();
        identity.IsRegularFile.ShouldBeFalse();
        identity.IsLink.ShouldBeFalse();
        ShouldMatchStat(identity, _root);
    }

    [Fact]
    public void A_link_is_read_as_the_link_and_not_followed()
    {
        string file = Path.Combine(_root, "target");
        File.WriteAllText(file, "a much longer content than the link itself holds");
        string link = Path.Combine(_root, "link");
        File.CreateSymbolicLink(link, file);

        FileIdentity identity = _reader.Read(link).ShouldNotBeNull();
        FileIdentity target = _reader.Read(file).ShouldNotBeNull();

        identity.IsLink.ShouldBeTrue();
        identity.IsRegularFile.ShouldBeFalse();
        identity.Inode.ShouldNotBe(target.Inode);
        identity.Size.ShouldBe(file.Length);
        ShouldMatchStat(identity, link);
    }

    [Theory]
    [InlineData("755")]
    [InlineData("775")]
    [InlineData("757")]
    [InlineData("700")]
    [InlineData("4755")]
    public void The_mode_bits_are_those_chmod_set(string octal)
    {
        string file = Path.Combine(_root, "program");
        File.WriteAllText(file, "x");
        Run("chmod", octal, file);

        _reader.Read(file).ShouldNotBeNull().Mode.ShouldBe(Convert.ToUInt32(octal, 8));
    }

    [Fact]
    public void A_missing_path_has_no_identity()
    {
        _reader.Read(Path.Combine(_root, "not-there")).ShouldBeNull();
        _reader.Read(Path.Combine(_root, "not-there", "deeper")).ShouldBeNull();
    }

    [Fact]
    public void The_users_primary_group_is_private_exactly_when_getent_says_it_is_named_as_the_user_with_no_members()
    {
        uint gid = uint.Parse(Run("id", "-g"), CultureInfo.InvariantCulture);
        string user = Run("id", "-un");
        string[] group = Run("getent", "group", gid.ToString(CultureInfo.InvariantCulture)).Split(':');
        bool expected = group[0] == user && group[3].Length == 0;

        _reader.IsPrivateGroup(gid).ShouldBe(expected);
    }

    /// <summary>Infosec N4 of the second round: "not there" (ENOENT) is told from every other reason statx gives no identity.</summary>
    [Fact]
    public void A_path_that_is_not_there_is_absent_and_one_that_cannot_be_reached_is_not()
    {
        Assert.SkipWhen(Run("id", "-u") == "0", "Root searches every folder whatever its mode.");
        string locked = Path.Combine(_root, "locked");
        Directory.CreateDirectory(locked);
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            _reader.Lookup(Path.Combine(_root, "nothing")).ShouldBe(new FileLookup(null, IsAbsent: true));
            _reader.Lookup(Path.Combine(locked, "x")).ShouldBe(new FileLookup(null, IsAbsent: false));
            _reader.Lookup(_root).Identity.ShouldNotBeNull();
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void A_group_that_is_not_the_users_primary_group_is_never_private()
    {
        uint gid = uint.Parse(Run("id", "-g"), CultureInfo.InvariantCulture);
        foreach (string other in Run("id", "-G").Split(' ', StringSplitOptions.RemoveEmptyEntries).Append("0").Append("65534"))
        {
            uint candidate = uint.Parse(other, CultureInfo.InvariantCulture);
            if (candidate != gid)
            {
                _reader.IsPrivateGroup(candidate).ShouldBeFalse(other);
            }
        }
    }

    [Fact]
    public void A_group_id_with_no_group_is_not_private()
    {
        _reader.IsPrivateGroup(4_000_000_000).ShouldBeFalse();
    }

    [Fact]
    public async Task A_small_regular_file_is_read_and_nothing_else_is()
    {
        // Feature 0005, infosec F-2. Were the open to wait on the FIFO this test would never end, so that case runs on
        // another thread with a bound, and a writer lets the blocked open go.
        string file = Path.Combine(_root, "small");
        File.WriteAllText(file, "twelve bytes");
        string link = Path.Combine(_root, "link");
        File.CreateSymbolicLink(link, file);
        string fifo = Path.Combine(_root, "fifo");
        Run("mkfifo", fifo);
        string folder = Path.Combine(_root, "folder");
        Directory.CreateDirectory(folder);
        string device = Path.Combine(_root, "zero");
        File.CreateSymbolicLink(device, "/dev/zero");

        Task<byte[]?> fromFifo = Task.Run(() => _reader.ReadSmallRegularFile(fifo, 100), TestContext.Current.CancellationToken);
        bool returned;
        try
        {
            // A bound on a call that must not block: a read that does not block returns at once, and one that blocks never
            // would. The 5 s result decides the outcome (returned or not), so it is not a wait for anything to catch up.
            await fromFifo.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            returned = true;
        }
        catch (TimeoutException)
        {
            returned = false;
        }

        if (!returned)
        {
            using Process writer = Process.Start(new ProcessStartInfo("timeout") { ArgumentList = { "2", "sh", "-c", ": > \"$1\"", "sh", fifo }, UseShellExecute = false })!;
            writer.WaitForExit(TimeSpan.FromSeconds(5));
        }

        returned.ShouldBeTrue();
        (await fromFifo).ShouldBeNull();
        _reader.ReadSmallRegularFile(file, 12).ShouldBe("twelve bytes"u8.ToArray());
        _reader.ReadSmallRegularFile(file, 11).ShouldBeNull();
        _reader.ReadSmallRegularFile(link, 100).ShouldBeNull();
        _reader.ReadSmallRegularFile(device, 100).ShouldBeNull();
        _reader.ReadSmallRegularFile(folder, 100).ShouldBeNull();
        _reader.ReadSmallRegularFile("/dev/zero", 100).ShouldBeNull();
        _reader.ReadSmallRegularFile(Path.Combine(_root, "absent"), 100).ShouldBeNull();
    }

    private static void ShouldMatchStat(FileIdentity identity, string path)
    {
        // %d device number, %i inode, %s size, %u owner, %g group, %a mode in octal, %.3Y mtime and %.3Z ctime with milliseconds.
        string[] fields = Run("stat", "-c", "%d %i %s %u %g %a %.3Y %.3Z", path).Split(' ');
        identity.Device.ShouldBe(ulong.Parse(fields[0], CultureInfo.InvariantCulture));
        identity.Inode.ShouldBe(ulong.Parse(fields[1], CultureInfo.InvariantCulture));
        identity.Size.ShouldBe(long.Parse(fields[2], CultureInfo.InvariantCulture));
        identity.OwnerId.ShouldBe(uint.Parse(fields[3], CultureInfo.InvariantCulture));
        identity.GroupId.ShouldBe(uint.Parse(fields[4], CultureInfo.InvariantCulture));
        identity.Mode.ShouldBe(Convert.ToUInt32(fields[5], 8));
        identity.ModifiedUnixMs.ShouldBe((long)decimal.Truncate(decimal.Parse(fields[6], CultureInfo.InvariantCulture) * 1000));
        identity.ChangedUnixMs.ShouldBe((long)decimal.Truncate(decimal.Parse(fields[7], CultureInfo.InvariantCulture) * 1000));
    }

    /// <summary>Runs a coreutils command with an argument list (no shell) and returns its trimmed output.</summary>
    private static string Run(string program, params string[] arguments)
    {
        ProcessStartInfo info = new(program) { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(info)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.ShouldBe(0, $"{program} failed");
        return output.Trim();
    }
}
