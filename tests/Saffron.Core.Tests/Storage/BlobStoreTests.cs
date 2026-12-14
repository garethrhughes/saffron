using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Diagnostics;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Storage;

/// <summary>Feature 0002, section 4.3 and D-8: over 8 KiB to a blob, capped at 4 MiB, one folder per thread.</summary>
public sealed class BlobStoreTests : IDisposable
{
    private const string Thread = "0193a6f0c0de7000a000000000000001";

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-blobs-").FullName;
    private readonly TestAppPaths _paths;
    private readonly BlobStore _blobs;

    public BlobStoreTests()
    {
        _paths = new TestAppPaths(_root);
        _blobs = new BlobStore(_paths, NullLogger<BlobStore>.Instance);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Eight_KiB_or_less_stays_inline_and_writes_nothing()
    {
        _blobs.WriteIfLarge(Thread, new string('a', BlobStore.InlineLimitBytes)).ShouldBeNull();

        Directory.Exists(_paths.BlobRoot).ShouldBeFalse();
    }

    [Fact]
    public void The_limit_counts_utf8_bytes_not_characters()
    {
        // 4,097 characters of two bytes each: under 8 KiB in characters, over it in UTF-8.
        string text = new('é', (BlobStore.InlineLimitBytes / 2) + 1);

        _blobs.WriteIfLarge(Thread, text).ShouldNotBeNull();
    }

    [Fact]
    public void Over_8_KiB_is_written_under_the_threads_folder_named_by_its_sha256()
    {
        string text = new('b', BlobStore.InlineLimitBytes + 1);

        BlobWrite written = _blobs.WriteIfLarge(Thread, text).ShouldNotBeNull();

        byte[] bytes = Encoding.UTF8.GetBytes(text);
        written.Hash.ShouldBe(Convert.ToHexStringLower(SHA256.HashData(bytes)));
        written.Truncated.ShouldBeFalse();
        File.ReadAllBytes(Path.Combine(_paths.BlobDirectory(Thread), written.Hash)).ShouldBe(bytes);
        Directory.GetFiles(_paths.BlobDirectory(Thread)).ShouldHaveSingleItem();
    }

    [Fact]

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void A_blob_and_its_folders_can_be_opened_only_by_their_owner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "File modes are checked on Unix only.");

        BlobWrite written = _blobs.WriteIfLarge(Thread, new string('c', BlobStore.InlineLimitBytes + 1)).ShouldNotBeNull();

        File.GetUnixFileMode(_paths.BlobRoot).ShouldBe(PrivateFiles.DirectoryMode);
        File.GetUnixFileMode(_paths.BlobDirectory(Thread)).ShouldBe(PrivateFiles.DirectoryMode);
        File.GetUnixFileMode(Path.Combine(_paths.BlobDirectory(Thread), written.Hash)).ShouldBe(PrivateFiles.FileMode);
    }

    [Fact]
    public void Over_4_MiB_keeps_the_first_4_MiB_and_says_it_was_cut()
    {
        string text = new('d', BlobStore.CapBytes + 100);

        BlobWrite written = _blobs.WriteIfLarge(Thread, text).ShouldNotBeNull();

        written.Truncated.ShouldBeTrue();
        new FileInfo(Path.Combine(_paths.BlobDirectory(Thread), written.Hash)).Length.ShouldBe(BlobStore.CapBytes);
    }

    [Fact]
    public void A_cut_never_splits_a_character()
    {
        // One byte of 'x' then three-byte characters: the 4 MiB boundary falls inside one of them.
        string text = "x" + new string('€', (BlobStore.CapBytes / 3) + 10);

        BlobWrite written = _blobs.WriteIfLarge(Thread, text).ShouldNotBeNull();

        byte[] kept = File.ReadAllBytes(Path.Combine(_paths.BlobDirectory(Thread), written.Hash));
        kept.Length.ShouldBeLessThanOrEqualTo(BlobStore.CapBytes);
        Encoding.UTF8.GetString(kept).ShouldNotContain('�');
        written.Hash.ShouldBe(Convert.ToHexStringLower(SHA256.HashData(kept)));
    }

    [Fact]
    public void A_blob_that_exists_is_not_written_again()
    {
        string text = new('e', BlobStore.InlineLimitBytes + 1);
        BlobWrite first = _blobs.WriteIfLarge(Thread, text).ShouldNotBeNull();
        string file = Path.Combine(_paths.BlobDirectory(Thread), first.Hash);
        DateTime written = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, written);

        BlobWrite second = _blobs.WriteIfLarge(Thread, text).ShouldNotBeNull();

        second.ShouldBe(first);
        File.GetLastWriteTimeUtc(file).ShouldBe(written);
        Directory.GetFiles(_paths.BlobDirectory(Thread)).ShouldHaveSingleItem();
    }

    [Fact]
    public void A_folder_that_cannot_be_made_is_an_io_failure_for_the_caller()
    {
        File.WriteAllText(Path.Combine(_root, "blobs"), "a file where the folder should be");

        Should.Throw<IOException>(() => _blobs.WriteIfLarge(Thread, new string('f', BlobStore.InlineLimitBytes + 1)));
    }

    /// <summary>Infosec over c90393f, L-3: a blob file grown past the cap (not by Saffron) is read only up to it and a margin.</summary>
    [Fact]
    public async Task A_blob_is_read_no_further_than_its_cap_and_a_margin()
    {
        string hash = new('a', 64);
        string folder = _paths.BlobDirectory(Thread);
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, hash), new string('x', BlobStore.CapBytes + (2 * BlobStore.ReadMarginBytes)), TestContext.Current.CancellationToken);

        string? text = await _blobs.ReadAsync(Thread, hash, TestContext.Current.CancellationToken);

        text!.Length.ShouldBe(BlobStore.CapBytes + BlobStore.ReadMarginBytes);
    }
}
