using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// Pinning the CLI (feature 0002, sections 2.2 and 2.3 with departure X-4; AC-1, AC-2, AC-3), on fake file
/// identities laid out as the owner's install is: a link in <c>bin</c> to a versioned file in a folder that is
/// group-writable by the user's private group.
/// </summary>
public sealed class RuntimeResolverTests : IDisposable
{
    private readonly AdapterFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task Resolving_records_the_final_targets_identity()
    {
        _fixture.Launcher.Enqueue("2.1.332 (Claude Code)");
        FileIdentity target = _fixture.Files.Identities[AdapterFixture.Executable];

        RuntimeResolution resolution = await ResolveAsync();

        resolution.ShouldBe(new RuntimeResolution(
            new RuntimePin(AdapterFixture.Found, AdapterFixture.Executable, target.Device, target.Inode, target.Size, target.ModifiedUnixMs, "2.1.332", _fixture.Time.GetUtcNow().ToUnixTimeMilliseconds(), target.ChangedUnixMs, AdapterFixture.CliSha256),
            null, AdapterFixture.Found, AdapterFixture.Executable, "2.1.332"));
        ProcessStart version = _fixture.Launcher.Starts.ShouldHaveSingleItem();
        version.FileName.ShouldBe(AdapterFixture.Executable);
        version.Arguments.ShouldBe(["--version"]);
        version.Environment.ShouldNotContainKey("CLAUDE_CODE_OAUTH_TOKEN");
        version.Environment["CLAUDE_CONFIG_DIR"].ShouldBe(_fixture.Options.ProbeStateDirectory);
        _fixture.PathSearches.ShouldBe(1);
        string log = string.Join('\n', _fixture.Log.Lines);
        log.ShouldContain("CLI runtime resolve: ok; version 2.1.332; 1 link hops; found differs from target True");
        log.ShouldNotContain("saffron-fixture");
    }

    [Fact]
    public async Task A_claude_put_earlier_on_path_after_pinning_is_never_started_by_a_turn()
    {
        _fixture.Launcher.Enqueue("2.1.332 (Claude Code)");
        RuntimePin pin = (await ResolveAsync()).Pin.ShouldNotBeNull();
        _fixture.Options = _fixture.Options with { FindExecutable = (_, _) => "/opt/elsewhere/bin/claude" };
        _fixture.Launcher.Enqueue(Recorded.Lines("tools"));

        await _fixture.RunAsync(_fixture.ToolRequest() with { Runtime = pin });

        _fixture.Launcher.Starts.Count.ShouldBe(2);
        _fixture.Launcher.Starts[1].FileName.ShouldBe(AdapterFixture.Executable);
        _fixture.PathSearches.ShouldBe(1);
    }

    [Fact]
    public async Task Nothing_on_the_path_is_runtime_missing_and_starts_nothing()
    {
        _fixture.ExecutableIsOnPath = false;

        (await ResolveAsync()).ShouldBe(new RuntimeResolution(null, "runtime_missing", null, null, null));
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_file_identities_every_resolution_is_refused_before_anything_starts()
    {
        _fixture.Files.IsSupported = false;

        (await ResolveAsync()).ShouldBe(new RuntimeResolution(null, "refused_unsupported_platform", AdapterFixture.Found, null, null));
        _fixture.Launcher.Starts.ShouldBeEmpty();
        _fixture.Provider.CheckRuntime(_fixture.Pin()).ShouldBe("refused_unsupported_platform");
    }

    public static TheoryData<string, string> OwnerRefusals => new()
    {
        { "the target", AdapterFixture.Executable },
        { "the folder holding the target", AdapterFixture.VersionsFolder },
        { "the link", AdapterFixture.Found },
        { "the folder holding the link", AdapterFixture.BinFolder },
    };

    [Theory]
    [MemberData(nameof(OwnerRefusals))]
    public async Task Anything_in_the_chain_owned_by_another_user_is_refused(string what, string path)
    {
        _ = what;
        _fixture.Files.Change(path, identity => identity with { OwnerId = FakeFileIdentityReader.OtherUser });

        await ShouldBeRefusedAsync("refused_owner");
    }

    [Fact]
    public async Task Files_and_folders_owned_by_root_are_accepted()
    {
        foreach (string path in (string[])[AdapterFixture.Executable, AdapterFixture.VersionsFolder, AdapterFixture.Found, AdapterFixture.BinFolder])
        {
            _fixture.Files.Change(path, identity => identity with { OwnerId = 0, GroupId = 0 });
        }

        _fixture.Files.Change(AdapterFixture.VersionsFolder, identity => identity with { Mode = 0x1ED });
        _fixture.Launcher.Enqueue("2.1.332 (Claude Code)");

        (await ResolveAsync()).Pin.ShouldNotBeNull();
    }

    public static TheoryData<string, uint> ModeRefusals => new()
    {
        { AdapterFixture.Executable, 0x1EF /* 0757 other-write */ },
        { AdapterFixture.VersionsFolder, 0x1FF /* 0777 */ },
        { AdapterFixture.BinFolder, 0x3FF /* 01777 sticky and other-write */ },
        { AdapterFixture.BinFolder, 0x1EF /* 0757 */ },
    };

    [Theory]
    [MemberData(nameof(ModeRefusals))]
    public async Task Other_write_anywhere_in_the_chain_is_refused_sticky_folders_included(string path, uint mode)
    {
        _fixture.Files.Change(path, identity => identity with { Mode = mode });

        await ShouldBeRefusedAsync("refused_mode");
    }

    [Theory]
    [InlineData(AdapterFixture.VersionsFolder)]
    [InlineData(AdapterFixture.Executable)]
    public async Task Group_write_is_refused_unless_the_group_is_the_users_private_group(string path)
    {
        _fixture.Files.Change(path, identity => identity with { Mode = 0x1FD /* 0775 */, GroupId = FakeFileIdentityReader.UsersGroup });

        await ShouldBeRefusedAsync("refused_mode");
    }

    [Fact]
    public async Task Group_write_by_the_users_private_group_is_accepted_as_the_installer_leaves_it()
    {
        // The fixture's versions folder is 0775 in the user's private group, as V-1 found the owner's.
        _fixture.Files.Identities[AdapterFixture.VersionsFolder].Mode.ShouldBe(0x1FDu);
        _fixture.Files.Change(AdapterFixture.Executable, identity => identity with { Mode = 0x1FD });
        _fixture.Launcher.Enqueue("2.1.332 (Claude Code)");

        (await ResolveAsync()).Pin.ShouldNotBeNull();

        _fixture.Files.PrivateGroups.Clear();
        _fixture.Provider.CheckRuntime(_fixture.Pin()).ShouldBe("refused_mode");
    }

    public static TheoryData<string, string, uint?, uint?> AncestorRefusals => new()
    {
        { "/opt", "refused_mode", null, 0x1FF /* 0777 */ },
        { "/opt/saffron-fixture", "refused_owner", FakeFileIdentityReader.OtherUser, null },
        { "/opt", "refused_mode", null, 0x1FD /* 0775, group not private */ },
        { "/opt", "refused_mode", FakeFileIdentityReader.User, 0x3FF /* 01777, sticky but not root's */ },
        { "/opt/saffron-fixture/bin", "refused_mode", 0u, 0x3FF /* the holder is not excused by the sticky bit */ },
    };

    /// <summary>
    /// The second review (pending the owner's review): a root-owned folder above the chain with the sticky bit, as
    /// <c>/tmp</c> is, lets others add entries but not rename or remove the user's, so it cannot be used to put
    /// another chain in place of this one. It is accepted whatever its write bits.
    /// </summary>
    [Theory]
    [InlineData("/")]
    [InlineData("/opt")]
    [InlineData("/opt/saffron-fixture")]
    public async Task A_root_owned_sticky_folder_above_the_chain_is_accepted(string folder)
    {
        _fixture.Files.Change(folder, identity => identity with { OwnerId = 0, GroupId = FakeFileIdentityReader.UsersGroup, Mode = 0x3FF /* 01777 */ });
        _fixture.Launcher.Enqueue("2.1.332 (Claude Code)");

        (await ResolveAsync()).Pin.ShouldNotBeNull();
    }

    /// <summary>
    /// Infosec F8: whoever can write a folder above the chain can rename the chain away and put another in its
    /// place, so every folder up to the root is held to the same owner and mode rules (X-4's private group kept).
    /// </summary>
    [Theory]
    [MemberData(nameof(AncestorRefusals))]
    public async Task A_folder_above_the_chain_that_someone_else_can_write_is_refused(string folder, string code, uint? owner, uint? mode)
    {
        _fixture.Files.Change(folder, identity => identity with
        {
            OwnerId = owner ?? identity.OwnerId,
            Mode = mode ?? identity.Mode,
            GroupId = FakeFileIdentityReader.UsersGroup,
        });

        await ShouldBeRefusedAsync(code);
    }

    [Fact]
    public async Task A_folder_above_the_chain_writable_by_the_users_private_group_is_accepted()
    {
        _fixture.Files.Change("/opt/saffron-fixture", identity => identity with { OwnerId = FakeFileIdentityReader.User, GroupId = FakeFileIdentityReader.User, Mode = 0x1FD });
        _fixture.Launcher.Enqueue("2.1.332 (Claude Code)");

        (await ResolveAsync()).Pin.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_link_mode_is_not_read()
    {
        // Linux gives every link 0777 and never consults it; the fixture's link has it.
        _fixture.Files.Identities[AdapterFixture.Found].Mode.ShouldBe(0x1FFu);
        _fixture.Launcher.Enqueue("2.1.332 (Claude Code)");

        (await ResolveAsync()).Pin.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_target_that_is_not_a_regular_file_is_refused()
    {
        _fixture.Files.Folder(AdapterFixture.Executable);

        await ShouldBeRefusedAsync("refused_not_file");
    }

    [Fact]
    public async Task A_link_loop_is_refused()
    {
        _fixture.Files.Identities.Remove(AdapterFixture.Executable);
        _fixture.Files.Link(AdapterFixture.Executable, AdapterFixture.Found);

        await ShouldBeRefusedAsync("refused_not_file");
    }

    [Fact]
    public async Task A_script_is_refused_because_its_interpreter_is_not_pinned()
    {
        _fixture.FirstBytes[AdapterFixture.Executable] = "#!/u"u8.ToArray();

        await ShouldBeRefusedAsync("refused_script");
    }

    /// <summary>
    /// Slice 3's code review (2026-12-07 design answers, M-2): a script is refused with the code the engine words on its
    /// own, so the card does not tell the user to fix the file's permissions.
    /// </summary>
    [Fact]
    public async Task A_script_is_refused_with_the_code_the_card_words_as_a_script()
    {
        _fixture.FirstBytes[AdapterFixture.Executable] = "#!/u"u8.ToArray();

        (await ResolveAsync()).RefusedCode.ShouldBe(RuntimeRefusalCodes.Script);
    }

    /// <summary>M-2: a program that gives no version is refused with the code the engine words on its own.</summary>
    [Fact]
    public async Task A_target_that_prints_no_version_is_refused_with_the_code_the_card_words_as_no_version()
    {
        _fixture.Launcher.Enqueue(string.Empty);

        (await ResolveAsync()).RefusedCode.ShouldBe(RuntimeRefusalCodes.NoVersion);
    }

    [Theory]
    [InlineData("Segmentation fault")]
    [InlineData("")]
    public async Task A_target_that_prints_no_version_is_refused(string printed)
    {
        _fixture.Launcher.Enqueue(printed);

        RuntimeResolution resolution = await ResolveAsync();

        resolution.Pin.ShouldBeNull();
        resolution.RefusedCode.ShouldBe("refused_no_version");
        _fixture.Launcher.Starts.ShouldHaveSingleItem().FileName.ShouldBe(AdapterFixture.Executable);
    }

    /// <summary>Moved from slice 1's probe tests when the probe was removed (D-14).</summary>
    [Fact]
    public async Task A_target_that_cannot_be_started_is_refused_with_no_pin()
    {
        _fixture.Launcher.ProgramIsMissing = true;

        RuntimeResolution resolution = await ResolveAsync();

        resolution.Pin.ShouldBeNull();
        resolution.RefusedCode.ShouldBe("refused_no_version");
    }

    [Fact]
    public async Task A_version_from_a_process_that_then_fails_is_refused()
    {
        FakeChildProcess process = _fixture.Launcher.Enqueue("2.1.332 (Claude Code)");
        process.ExitsWhenInputCloses = false;
        process.Exit(1);

        (await ResolveAsync()).RefusedCode.ShouldBe("refused_no_version");
    }

    [Fact]
    public async Task A_target_that_does_not_answer_within_ten_seconds_is_refused_and_killed()
    {
        FakeChildProcess process = _fixture.Launcher.Enqueue();
        process.ExitsWhenInputCloses = false;
        Task<RuntimeResolution> resolving = ResolveAsync();
        await process.InputClosed.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        _fixture.Time.Advance(TimeSpan.FromSeconds(10));

        (await resolving.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken)).RefusedCode.ShouldBe("refused_no_version");
        process.WasKilled.ShouldBeTrue();
    }

    [Fact]
    public async Task A_target_that_changes_while_its_version_is_asked_is_refused()
    {
        _fixture.Launcher.OnStart = _ => _fixture.Files.Change(AdapterFixture.Executable, identity => identity with { Size = identity.Size + 1 });
        _fixture.Launcher.Enqueue("2.1.332 (Claude Code)");

        RuntimeResolution resolution = await ResolveAsync();

        resolution.ShouldBe(new RuntimeResolution(null, "refused_changed_during_check", AdapterFixture.Found, AdapterFixture.Executable, "2.1.332"));
    }

    [Fact]
    public void Checking_an_unchanged_pin_passes_and_starts_nothing()
    {
        _fixture.Provider.CheckRuntime(_fixture.Pin()).ShouldBeNull();

        _fixture.Launcher.Starts.ShouldBeEmpty();
        _fixture.PathSearches.ShouldBe(0);
    }

    public static TheoryData<string> IdentityFields => new() { "device", "inode", "size", "mtime", "ctime" };

    [Theory]
    [MemberData(nameof(IdentityFields))]
    public void A_target_whose_identity_differs_from_the_pin_has_changed(string field)
    {
        RuntimePin pin = _fixture.Pin();
        _fixture.Files.Change(AdapterFixture.Executable, identity => field switch
        {
            "device" => identity with { Device = identity.Device + 1 },
            "inode" => identity with { Inode = identity.Inode + 1 },
            "size" => identity with { Size = identity.Size + 1 },
            "ctime" => identity with { ChangedUnixMs = identity.ChangedUnixMs + 1 },
            _ => identity with { ModifiedUnixMs = identity.ModifiedUnixMs + 1 },
        });

        _fixture.Provider.CheckRuntime(pin).ShouldBe("runtime_changed");
    }

    /// <summary>V-1: an update re-points the link to a new version and leaves the pinned file where it was.</summary>
    [Fact]
    public void An_update_that_re_points_the_link_and_leaves_the_old_file_is_a_change()
    {
        RuntimePin pin = _fixture.Pin();
        string newer = AdapterFixture.VersionsFolder + "/2.1.400";
        _fixture.Files.File(newer);
        _fixture.Files.Link(AdapterFixture.Found, newer);

        _fixture.Provider.CheckRuntime(pin).ShouldBe("runtime_changed");
        _fixture.Files.Identities.ShouldContainKey(AdapterFixture.Executable);
    }

    [Fact]
    public void A_pinned_program_that_is_gone_has_changed()
    {
        RuntimePin pin = _fixture.Pin();
        _fixture.Files.Identities.Remove(AdapterFixture.Found);

        _fixture.Provider.CheckRuntime(pin).ShouldBe("runtime_changed");
    }

    [Fact]
    public void A_check_applies_the_refusals_again()
    {
        RuntimePin pin = _fixture.Pin();
        _fixture.Files.Change(AdapterFixture.BinFolder, identity => identity with { Mode = 0x1FF });

        _fixture.Provider.CheckRuntime(pin).ShouldBe("refused_mode");
        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI runtime check: refused_mode; version 2.1.332; 0 link hops", StringComparison.Ordinal));
    }

    private Task<RuntimeResolution> ResolveAsync() => _fixture.Provider.ResolveRuntimeAsync(TestContext.Current.CancellationToken);

    /// <summary>Refused by resolving before any process starts, and by checking a pin made before the change.</summary>
    private async Task ShouldBeRefusedAsync(string code)
    {
        RuntimeResolution resolution = await ResolveAsync();

        resolution.Pin.ShouldBeNull();
        resolution.RefusedCode.ShouldBe(code);
        resolution.FoundPath.ShouldBe(AdapterFixture.Found);
        _fixture.Launcher.Starts.ShouldBeEmpty();
        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI runtime resolve: " + code, StringComparison.Ordinal));
        if (_fixture.Files.Identities.TryGetValue(AdapterFixture.Executable, out FileIdentity? target) && target.IsRegularFile && code != "refused_script")
        {
            _fixture.Provider.CheckRuntime(new RuntimePin(AdapterFixture.Found, AdapterFixture.Executable, target.Device, target.Inode, target.Size, target.ModifiedUnixMs, "2.1.332", 0, target.ChangedUnixMs)).ShouldBe(code);
        }
    }
}
