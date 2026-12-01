using Saffron.Core.Diagnostics;
using Saffron.Platform.Linux.Files;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Files;

/// <summary>
/// The canary's <c>instructions</c> signal (feature 0004, section 7.3, tier 2 chosen by V2c-3, Z-2): an <c>IN_OPEN</c>
/// watch on named files, on real files.
/// </summary>
public sealed class InotifyOpenWatchTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-inotify-").FullName;
    private readonly InotifyOpenWatch _watch = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Planted(string name)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, "CANARY");
        return path;
    }

    [Fact]
    public void Inotify_is_supported_here()
    {
        _watch.IsSupported.ShouldBeTrue();
    }

    [Fact]
    public void A_watched_file_that_is_read_is_reported_and_one_that_is_not_is_not()
    {
        string read = Planted("CLAUDE.md");
        string untouched = Planted("CLAUDE.local.md");
        using IFileAccessWatchHandle handle = _watch.Watch([read, untouched]);

        _ = File.ReadAllText(read);

        handle.Opened().ShouldBe([read]);
    }

    [Fact]
    public void Nothing_opened_is_nothing_reported()
    {
        string planted = Planted("CLAUDE.md");
        using IFileAccessWatchHandle handle = _watch.Watch([planted]);

        handle.Opened().ShouldBeEmpty();
    }

    [Fact]
    public void A_stat_without_an_open_is_not_an_open()
    {
        string planted = Planted("CLAUDE.md");
        using IFileAccessWatchHandle handle = _watch.Watch([planted]);

        _ = new FileInfo(planted).Length;

        handle.Opened().ShouldBeEmpty();
    }

    [Fact]
    public void An_open_before_the_watch_started_is_not_reported()
    {
        string planted = Planted("CLAUDE.md");
        _ = File.ReadAllText(planted);

        using IFileAccessWatchHandle handle = _watch.Watch([planted]);

        handle.Opened().ShouldBeEmpty();
    }

    [Fact]
    public void A_file_that_cannot_be_watched_counts_as_opened()
    {
        // Fail closed: a watch that could not be set cannot say the file was not read.
        string missing = Path.Combine(_folder, "absent.md");
        using IFileAccessWatchHandle handle = _watch.Watch([missing]);

        handle.Opened().ShouldBe([missing]);
    }
}
