using Saffron.Contracts.Hosting;
using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// ADR 0059, point 3: the deny list and the checks on a listed toolchain folder, against real folders and links in a home
/// folder made for the test (never the user's). A refused folder is never bound; the check is made on the path resolved
/// through its links.
/// </summary>
public sealed class ToolchainFolderTests : IDisposable
{
    private readonly string _root;

    public ToolchainFolderTests()
    {
        _root = Directory.CreateTempSubdirectory("saffron-toolchains-").FullName;
        Home = Path.Combine(_root, "home");
        Data = Path.Combine(Home, ".local", "share", "saffron-test");
        foreach (string folder in (string[])[".ssh", ".config", ".dotnet", ".nuget/packages", ".nuget/NuGet", ".asdf/shims", ".asdf/bin", ".local/share/keyrings", "code"])
        {
            Directory.CreateDirectory(Path.Combine(Home, folder));
        }

        Directory.CreateDirectory(Data);
    }

    private string Home { get; }

    private string Data { get; }

    private string In(string relative) => Path.Combine(Home, relative);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private ToolchainRefusal? Check(string folder) => ToolchainFolders.Check(folder, Home, Data);

    [Fact]
    public void A_toolchain_folder_in_the_home_folder_may_be_bound()
    {
        Check(In(".dotnet")).ShouldBeNull();
    }

    [Theory]
    [InlineData(".ssh")]
    [InlineData(".config")]
    [InlineData(".nuget/NuGet")]
    [InlineData(".local/share/keyrings")]
    public void A_folder_on_the_deny_list_is_refused(string denied)
    {
        Check(In(denied)).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, In(denied)));
    }

    [Fact]
    public void A_folder_inside_one_on_the_deny_list_is_refused()
    {
        Directory.CreateDirectory(In(".config/sometool"));

        Check(In(".config/sometool")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, In(".config")));
    }

    [Fact]
    public void A_folder_holding_one_on_the_deny_list_is_refused()
    {
        Check(In(".nuget")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.HoldsDenied, In(".nuget/NuGet")));
    }

    [Fact]
    public void A_folder_that_would_hold_a_denied_one_is_refused_even_when_that_one_is_not_there_yet()
    {
        Directory.Delete(In(".local/share/keyrings"));

        Check(In(".local/share")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.HoldsDenied, In(".local/share/keyrings")));
    }

    [Fact]
    public void A_link_into_a_denied_folder_is_refused()
    {
        File.CreateSymbolicLink(In("tools"), In(".ssh"));

        Check(In("tools")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, In(".ssh")));
    }

    [Fact]
    public void A_path_through_a_link_into_a_denied_folder_is_refused()
    {
        Directory.CreateDirectory(In(".config/sdk"));
        File.CreateSymbolicLink(In("linked"), In(".config"));

        Check(In("linked/sdk")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, In(".config")));
    }

    [Fact]
    public void The_home_folder_itself_is_refused()
    {
        Check(Home).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Home));
    }

    [Fact]
    public void A_link_to_the_home_folder_is_refused()
    {
        File.CreateSymbolicLink(In("code/home"), Home);

        Check(In("code/home")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Home));
    }

    [Fact]
    public void Saffrons_data_folder_and_its_own_folder_in_home_are_refused()
    {
        Directory.CreateDirectory(In(AppIdentity.GlobalFolderName));

        Check(Data).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, Data));
        Check(In(AppIdentity.GlobalFolderName)).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, In(AppIdentity.GlobalFolderName)));
    }

    [Fact]
    public void A_provider_runtimes_own_folder_and_a_folder_holding_it_are_refused()
    {
        string runtime = In("code/runtime-login");
        Directory.CreateDirectory(runtime);

        ToolchainFolders.Check(runtime, Home, Data, runtimeFolders: [runtime]).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, runtime));
        ToolchainFolders.Check(In("code"), Home, Data, runtimeFolders: [runtime]).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.HoldsDenied, runtime));
    }

    [Fact]
    public void A_folder_outside_the_home_folder_is_refused()
    {
        Check(_root).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.OutsideHome));
    }

    [Fact]
    public void A_link_in_home_to_a_folder_outside_it_is_refused()
    {
        Directory.CreateDirectory(Path.Combine(_root, "elsewhere"));
        File.CreateSymbolicLink(In("out"), Path.Combine(_root, "elsewhere"));

        Check(In("out")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.OutsideHome));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("relative/path")]
    public void A_folder_that_is_not_there_or_not_a_full_path_is_refused(string folder)
    {
        Check(folder == "missing" ? In(folder) : folder).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.NotFound));
    }

    [Fact]
    public void The_plan_binds_each_allowed_folder_read_only_at_its_listed_path_from_its_resolved_one_and_leaves_out_each_refused()
    {
        File.CreateSymbolicLink(In(".dotnet-link"), In(".dotnet"));

        ToolchainPlan plan = ToolchainFolders.Plan(new ToolchainRequest(Home, Data, [In(".dotnet-link"), In(".ssh"), Home, In(".asdf")]), accountHome: null);

        plan.Binds.ShouldBe([new ToolchainBind(In(".dotnet"), In(".dotnet-link")), new ToolchainBind(In(".asdf"), In(".asdf"))]);
        plan.Refused.ShouldBe(2);
    }

    /// <summary>Feature 0047, D-S13: a folder is checked again each time a command's folders are bound, not only when it is added.</summary>
    [Fact]
    public void A_folder_that_becomes_a_link_into_a_denied_one_after_it_was_added_is_no_longer_bound()
    {
        Directory.CreateDirectory(In("sdk"));
        ToolchainRequest request = new(Home, Data, [In("sdk")]);
        Check(In("sdk")).ShouldBeNull();
        ToolchainFolders.Plan(request, accountHome: null).Binds.ShouldBe([new ToolchainBind(In("sdk"), In("sdk"))]);

        Directory.Delete(In("sdk"));
        File.CreateSymbolicLink(In("sdk"), In(".ssh"));

        ToolchainPlan next = ToolchainFolders.Plan(request, accountHome: null);
        (next.Binds.Count, next.Refused).ShouldBe((0, 1));
    }

    [Fact]
    public void The_search_path_gains_each_folders_shims_and_bin_and_a_folder_that_holds_a_program()
    {
        string dotnet = In(".dotnet/dotnet");
        File.WriteAllText(dotnet, "#!/bin/sh\n");
        File.SetUnixFileMode(dotnet, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        ToolchainPlan plan = ToolchainFolders.Plan(new ToolchainRequest(Home, Data, [In(".dotnet"), In(".nuget/packages"), In(".asdf")]), accountHome: null);

        plan.SearchPath.ShouldBe([In(".dotnet"), In(".asdf/shims"), In(".asdf/bin")]);
    }

    [Fact]
    public void Tool_homes_point_at_the_sandboxes_scratch_and_the_package_cache_is_named()
    {
        File.WriteAllText(In(".dotnet/dotnet"), "#!/bin/sh\n");
        File.SetUnixFileMode(In(".dotnet/dotnet"), UnixFileMode.UserRead | UnixFileMode.UserExecute);

        ToolchainPlan plan = ToolchainFolders.Plan(new ToolchainRequest(Home, Data, [In(".dotnet"), In(".nuget/packages")]), accountHome: null);

        // Feature 0055, AC-11: in the sandbox's own /run, which is empty for every command, and never in /tmp, which an agent's commands keep.
        plan.Environment["DOTNET_CLI_HOME"].ShouldBe("/run/saffron/home");

        // The .NET runtime keeps its named mutexes' files in $XDG_RUNTIME_DIR, which must exist, else in $HOME/.dotnet, bound
        // read-only: a folder only the command's user may enter, made by bwrap.
        plan.Environment["XDG_RUNTIME_DIR"].ShouldBe("/run/saffron/runtime");
        plan.PrivateFolders.ShouldBe(["/run/saffron/home", "/run/saffron/runtime"]);
        plan.Environment["NUGET_PACKAGES"].ShouldBe(In(".nuget/packages"));
        plan.Environment["DOTNET_ROOT"].ShouldBe(In(".dotnet"));
        plan.Environment["DOTNET_GENERATE_ASPNET_CERTIFICATE"].ShouldBe("false");
    }

    [Fact]
    public void No_listed_folder_adds_nothing()
    {
        ToolchainFolders.Plan(null, accountHome: null).ShouldBeSameAs(ToolchainPlan.None);
    }

    /// <summary>
    /// The provider runtime's own folder (the CLI's login and credentials, R-014) is not on this list: a vendor's folder name
    /// is written only in its adapter, so the head passes it in as a runtime folder, for the home folder and the account's
    /// own (<see cref="A_provider_runtimes_own_folder_and_a_folder_holding_it_are_refused"/>). Saffron's own folders are
    /// added for every channel (<see cref="Each_channels_own_folder_in_home_and_data_folder_are_refused"/>).
    /// </summary>
    [Fact]
    public void The_deny_list_names_every_folder_ADR_0059_and_its_review_name()
    {
        ToolchainFolders.DeniedInHome.ShouldBe(
        [
            ".ssh", ".gnupg", ".aws", ".config", ".docker", ".kube", ".netrc", ".git-credentials", ".local/share/keyrings",
            ".nuget/NuGet", ".npmrc", ".azure", ".pki", ".password-store", ".mozilla", ".thunderbird", ".var/app", "snap",
            ".microsoft", ".minikube", ".oci", ".vault-token",
        ]);
    }

    [Fact]
    public void Each_channels_own_folder_in_home_and_data_folder_are_refused()
    {
        AppIdentity.KnownChannels.ShouldBe([AppIdentity.DefaultChannel, AppIdentity.DevChannel, .. AppIdentity.KnownChannels.Skip(2)]);
        foreach (string channel in AppIdentity.KnownChannels)
        {
            Directory.CreateDirectory(In("." + channel));
            Directory.CreateDirectory(In(".local/share/" + channel));
            Check(In("." + channel)).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, In("." + channel)));
            Check(In(".local/share/" + channel)).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, In(".local/share/" + channel)));
        }
    }

    [Fact]
    public void The_other_channels_data_folder_beside_this_ones_is_refused()
    {
        string other = In("xdg-data/" + AppIdentity.KnownChannels.First(channel => channel != AppIdentity.Channel));
        Directory.CreateDirectory(other);

        ToolchainFolders.Check(other, Home, In("xdg-data/" + AppIdentity.Channel)).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, other));
    }

    [Theory]
    [InlineData("a:b")]
    [InlineData("tools:")]
    public void A_folder_whose_path_holds_a_colon_is_refused(string name)
    {
        Directory.CreateDirectory(In(name));

        Check(In(name)).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.BadPath));
    }

    [Fact]
    public void A_step_on_the_way_that_leads_into_a_denied_folder_is_refused_even_when_the_end_resolves_outside_it()
    {
        // ~/a -> ~/.ssh and ~/.ssh/b -> ~/tools: ~/a/b resolves to ~/tools, outside the deny list, but is reached through ~/.ssh.
        Directory.CreateDirectory(In("tools"));
        File.CreateSymbolicLink(In("a"), In(".ssh"));
        File.CreateSymbolicLink(In(".ssh/b"), In("tools"));

        Check(In("a/b")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, In(".ssh")));
    }

    [Fact]
    public void The_accounts_own_home_folder_and_its_deny_list_hold_when_it_differs_from_the_home_folder()
    {
        string account = In("code/account");
        Directory.CreateDirectory(Path.Combine(account, ".ssh"));
        Directory.CreateDirectory(Path.Combine(account, "tools"));

        ToolchainFolders.Check(account, Home, Data, accountHome: account).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Home));
        ToolchainFolders.Check(Path.Combine(account, ".ssh"), Home, Data, accountHome: account).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, Path.Combine(account, ".ssh")));
        ToolchainFolders.Check(Path.Combine(account, "tools"), Home, Data, accountHome: account).ShouldBeNull();
    }

    private ToolchainRefusal? CheckWritable(string folder, params string[] writable) =>
        ToolchainFolders.Check(folder, new ToolchainRequest(Home, Data, []) { WritableFolders = writable }, accountHome: null);

    [Fact]
    public void A_folder_commands_can_write_or_one_inside_it_is_refused()
    {
        string project = In("code/project");
        Directory.CreateDirectory(Path.Combine(project, "bin"));

        CheckWritable(project, project).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Writable, project));
        CheckWritable(Path.Combine(project, "bin"), project).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Writable, project));
    }

    [Fact]
    public void A_link_into_a_folder_commands_can_write_is_refused()
    {
        string project = In("code/project");
        Directory.CreateDirectory(project);
        File.CreateSymbolicLink(In("tools"), project);

        CheckWritable(In("tools"), project).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Writable, project));
    }

    [Fact]
    public void A_folder_holding_one_commands_can_write_is_refused()
    {
        string project = In("code/project");
        Directory.CreateDirectory(project);

        CheckWritable(In("code"), project).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.HoldsWritable, project));
    }

    [Fact]
    public void A_folder_beside_the_ones_commands_can_write_may_be_bound()
    {
        Directory.CreateDirectory(In("code/project"));

        CheckWritable(In(".dotnet"), In("code/project")).ShouldBeNull();
    }

    [Fact]
    public void The_plan_leaves_out_a_folder_commands_can_write()
    {
        string project = In("code/project");
        Directory.CreateDirectory(project);

        ToolchainPlan plan = ToolchainFolders.Plan(new ToolchainRequest(Home, Data, [project, In(".dotnet")]) { WritableFolders = [project] }, accountHome: null);

        plan.Binds.ShouldBe([new ToolchainBind(In(".dotnet"), In(".dotnet"))]);
        plan.Refused.ShouldBe(1);
    }

    [Fact]
    public void The_masks_name_the_dotnet_certificate_store_and_the_credential_files_toolchain_folders_hold()
    {
        ToolchainFolders.MaskedInHome.ShouldBe(
        [
            ".dotnet/corefx", ".cargo/credentials", ".cargo/credentials.toml", ".cargo/config", ".cargo/config.toml", ".gradle/gradle.properties",
            ".gradle/init.gradle", ".gradle/init.gradle.kts", ".gradle/init.d", ".m2/settings.xml", ".m2/settings-security.xml",
            ".terraform.d/credentials.tfrc.json", ".gem/credentials", ".pub-cache/credentials.json", ".android/adbkey", ".android/debug.keystore",
        ]);
    }

    [Fact]
    public void Cargos_own_config_and_gradles_init_scripts_under_a_listed_folder_are_laid_over()
    {
        Directory.CreateDirectory(In(".cargo/bin"));
        Directory.CreateDirectory(In(".gradle/init.d"));
        File.WriteAllText(In(".cargo/config.toml"), "[registry]\ntoken = \"x\"\n");
        File.WriteAllText(In(".gradle/init.gradle"), "// credentials\n");

        ToolchainPlan plan = ToolchainFolders.Plan(new ToolchainRequest(Home, Data, [In(".cargo"), In(".gradle")]), accountHome: null);

        plan.MaskedFolders.ShouldBe([In(".gradle/init.d")]);
        plan.MaskedFiles.ShouldBe([In(".cargo/config.toml"), In(".gradle/init.gradle")]);
    }

    [Fact]
    public void A_masked_folder_under_a_listed_one_is_laid_over_empty_and_a_masked_file_with_an_empty_file()
    {
        Directory.CreateDirectory(In(".dotnet/corefx/cryptography/x509stores/my"));
        Directory.CreateDirectory(In(".cargo/bin"));
        File.WriteAllText(In(".cargo/credentials.toml"), "token\n");

        ToolchainPlan plan = ToolchainFolders.Plan(new ToolchainRequest(Home, Data, [In(".dotnet"), In(".cargo")]), accountHome: null);

        plan.MaskedFolders.ShouldBe([In(".dotnet/corefx")]);
        plan.MaskedFiles.ShouldBe([In(".cargo/credentials.toml")]);
    }

    [Fact]
    public void A_mask_is_laid_at_the_listed_path_when_the_folder_is_listed_through_a_link()
    {
        Directory.CreateDirectory(In(".dotnet/corefx"));
        File.CreateSymbolicLink(In("dn"), In(".dotnet"));

        ToolchainPlan plan = ToolchainFolders.Plan(new ToolchainRequest(Home, Data, [In("dn")]), accountHome: null);

        plan.MaskedFolders.ShouldBe([In("dn/corefx")]);
    }

    [Fact]
    public void A_mask_follows_the_folder_its_parent_resolves_to()
    {
        // ~/.dotnet -> ~/sdks/dotnet, listed as ~/sdks: the store is ~/sdks/dotnet/corefx.
        Directory.CreateDirectory(In("sdks/dotnet/corefx"));
        Directory.Delete(In(".dotnet"));
        File.CreateSymbolicLink(In(".dotnet"), In("sdks/dotnet"));

        ToolchainPlan plan = ToolchainFolders.Plan(new ToolchainRequest(Home, Data, [In("sdks")]), accountHome: null);

        plan.MaskedFolders.ShouldBe([In("sdks/dotnet/corefx")]);
    }

    [Fact]
    public void A_listed_folder_inside_a_masked_one_is_refused()
    {
        Directory.CreateDirectory(In(".dotnet/corefx/cryptography/x509stores"));

        Check(In(".dotnet/corefx/cryptography/x509stores")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, In(".dotnet/corefx")));
    }

    [Fact]
    public void A_masked_path_that_is_not_there_lays_nothing()
    {
        ToolchainPlan plan = ToolchainFolders.Plan(new ToolchainRequest(Home, Data, [In(".dotnet")]), accountHome: null);

        (plan.MaskedFolders.Count, plan.MaskedFiles.Count).ShouldBe((0, 0));
    }

    // --- PATH (C-3)

    [Fact]
    public void A_program_folder_that_leads_into_a_folder_commands_can_write_is_left_off_PATH()
    {
        string project = In("code/proj");
        Directory.CreateDirectory(Path.Combine(project, "bin"));
        Directory.CreateDirectory(In("tool/shims"));
        Directory.CreateSymbolicLink(In("tool/bin"), Path.Combine(project, "bin"));

        ToolchainPlan plan = ToolchainFolders.Plan(new ToolchainRequest(Home, Data, [In("tool")]) { WritableFolders = [project] }, accountHome: null);

        plan.Binds.ShouldBe([new ToolchainBind(In("tool"), In("tool"))]);
        plan.SearchPath.ShouldBe([In("tool/shims")]);
    }

    [Fact]
    public void A_program_folder_that_leads_to_a_folder_holding_one_commands_can_write_is_left_off_PATH()
    {
        string project = In("code/proj");
        Directory.CreateDirectory(project);
        Directory.CreateDirectory(In("tool"));
        Directory.CreateSymbolicLink(In("tool/shims"), In("code"));

        ToolchainPlan plan = ToolchainFolders.Plan(new ToolchainRequest(Home, Data, [In("tool")]) { WritableFolders = [project] }, accountHome: null);

        plan.SearchPath.ShouldBeEmpty();
    }

    // --- the deny list and the masks over every shown folder

    private SandboxPolicy Shown(string work, params string[] around) =>
        new(work, [], [Home, Data], new Dictionary<string, string>(StringComparer.Ordinal) { ["HOME"] = Home }) { ReadOnlyAround = around };

    [Fact]
    public void A_credential_file_and_a_denied_folder_the_rest_of_the_work_tree_holds_are_laid_over()
    {
        Directory.CreateDirectory(In(".cargo/proj"));
        File.WriteAllText(In(".cargo/credentials.toml"), "token\n");
        Directory.CreateDirectory(In(".nuget/proj"));

        ShownOverlays overlays = ToolchainFolders.Overlays(Shown(In(".cargo/proj"), In(".cargo"), In(".nuget")), accountHome: null);

        overlays.Folders.ShouldBe([In(".nuget/NuGet")]);
        overlays.Files.ShouldBe([In(".cargo/credentials.toml")]);
    }

    [Fact]
    public void A_credential_file_the_working_folder_holds_is_laid_over()
    {
        Directory.CreateDirectory(In(".m2"));
        File.WriteAllText(In(".m2/settings.xml"), "password\n");

        ToolchainFolders.Overlays(Shown(In(".m2")), accountHome: null).Files.ShouldBe([In(".m2/settings.xml")]);
    }

    [Fact]
    public void A_denied_folder_that_holds_the_working_folder_is_not_laid_over()
    {
        Directory.CreateDirectory(In(".config/tool/proj"));

        ShownOverlays overlays = ToolchainFolders.Overlays(Shown(In(".config/tool/proj"), Home), accountHome: null);

        overlays.Folders.ShouldNotContain(In(".config"));
    }

    [Fact]
    public void A_credential_entry_that_is_a_link_is_not_laid_over()
    {
        Directory.CreateDirectory(In(".cargo/proj"));
        File.CreateSymbolicLink(In(".cargo/credentials.toml"), In("elsewhere.toml"));
        File.WriteAllText(In("elsewhere.toml"), "token\n");

        ShownOverlays overlays = ToolchainFolders.Overlays(Shown(In(".cargo/proj"), In(".cargo")), accountHome: null);

        (overlays.Folders.Count, overlays.Files.Count).ShouldBe((0, 0));
    }

    // --- a link out of home (N-2) and the folders above a mask in the working folder (F-4)

    [Fact]
    public void A_denied_folder_and_a_masked_file_that_link_outside_every_hidden_folder_are_laid_over_at_their_targets()
    {
        string outside = Directory.CreateDirectory(Path.Combine("/var/tmp", "saffron-n2-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(outside, "ssh"));
            File.WriteAllText(Path.Combine(outside, "credentials.toml"), "token\n");
            Directory.Delete(In(".ssh"));
            Directory.CreateSymbolicLink(In(".ssh"), Path.Combine(outside, "ssh"));
            Directory.CreateDirectory(In(".cargo"));
            File.CreateSymbolicLink(In(".cargo/credentials.toml"), Path.Combine(outside, "credentials.toml"));

            ShownOverlays overlays = ToolchainFolders.Overlays(Shown(In("code")), accountHome: null);

            overlays.Folders.ShouldContain(Path.Combine(outside, "ssh"));
            overlays.Files.ShouldContain(Path.Combine(outside, "credentials.toml"));
            overlays.OutsideHidden.ShouldBe(2);
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void A_target_inside_a_hidden_folder_is_not_laid_over_again()
    {
        Directory.CreateDirectory(In("keys"));
        Directory.Delete(In(".ssh"));
        Directory.CreateSymbolicLink(In(".ssh"), In("keys"));

        ShownOverlays overlays = ToolchainFolders.Overlays(Shown(In("code")), accountHome: null);

        overlays.Folders.ShouldNotContain(In("keys"));
    }

    [Fact]
    public void A_target_inside_the_sandboxs_own_tmp_is_not_laid_over()
    {
        string scratch = Directory.CreateDirectory(Path.Combine("/tmp", "saffron-n2-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            Directory.Delete(In(".ssh"));
            Directory.CreateSymbolicLink(In(".ssh"), scratch);

            ToolchainFolders.Overlays(Shown(In("code")), accountHome: null).Folders.ShouldNotContain(scratch);
        }
        finally
        {
            Directory.Delete(scratch);
        }
    }

    [Fact]
    public void Each_folder_between_the_working_folder_and_a_mask_in_it_is_pinned_parents_first()
    {
        string work = In("code");
        Directory.CreateDirectory(Path.Combine(work, "share", "keyrings"));
        Directory.CreateDirectory(Path.Combine(work, "a", "b"));

        IReadOnlyList<string> pinned = ToolchainFolders.PinnedAbove(
            work, [Path.Combine(work, "share", "keyrings"), Path.Combine(work, "a", "b", "c.toml"), Path.Combine(work, "direct.toml"), In(".ssh")]);

        pinned.ShouldBe([Path.Combine(work, "a"), Path.Combine(work, "share"), Path.Combine(work, "a", "b")]);
    }

    [Fact]
    public void A_step_above_a_mask_that_is_a_link_is_not_pinned()
    {
        string work = In("code");
        Directory.CreateDirectory(Path.Combine(work, "real", "keyrings"));
        Directory.CreateSymbolicLink(Path.Combine(work, "share"), Path.Combine(work, "real"));

        ToolchainFolders.PinnedAbove(work, [Path.Combine(work, "share", "keyrings")]).ShouldBeEmpty();
    }

    // --- a denied or masked path through a link in the working folder (C-1)

    [Fact]
    public void A_denied_path_that_passes_through_a_link_inside_the_working_folder_is_named()
    {
        Directory.Delete(In(".local/share"), recursive: true);
        Directory.CreateDirectory(In(".local/a/b/keyrings"));
        Directory.CreateSymbolicLink(In(".local/share"), In(".local/a/b"));

        ToolchainFolders.LinkedInWorkingFolder(Shown(In(".local")), accountHome: null).ShouldBe(In(".local/share/keyrings"));
    }

    [Fact]
    public void A_masked_path_that_is_itself_a_link_inside_the_working_folder_is_named()
    {
        Directory.CreateDirectory(In(".cargo"));
        File.WriteAllText(In(".cargo/kept.toml"), "token\n");
        File.CreateSymbolicLink(In(".cargo/credentials.toml"), In(".cargo/kept.toml"));

        ToolchainFolders.LinkedInWorkingFolder(Shown(In(".cargo")), accountHome: null).ShouldBe(In(".cargo/credentials.toml"));
    }

    [Fact]
    public void A_working_folder_with_no_link_below_it_names_nothing() =>
        ToolchainFolders.LinkedInWorkingFolder(Shown(In(".local")), accountHome: null).ShouldBeNull();

    [Fact]
    public void A_link_that_is_the_way_to_the_working_folder_names_nothing()
    {
        Directory.Delete(In(".local"), recursive: true);
        Directory.CreateDirectory(In("real/.local/share/keyrings"));
        Directory.CreateSymbolicLink(In(".local"), In("real/.local"));

        ToolchainFolders.LinkedInWorkingFolder(Shown(In("real/.local")), accountHome: null).ShouldBeNull();
    }
}
