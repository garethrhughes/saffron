using Saffron.Contracts.Hosting;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Tests;

public sealed class AppPathsTests
{
    private static readonly string Root = Path.GetPathRoot(Path.GetTempPath())!;

    [Fact]
    public void Uses_the_channels_folder_on_linux()
    {
        string share = Path.Combine(Root, "home", "someone", ".local", "share");

        AppPaths.Under(share, linuxNaming: true).DataDirectory.ShouldBe(Path.Combine(share, AppIdentity.DataFolderName));
    }

    [Fact]
    public void Uses_the_product_name_on_macos_and_windows()
    {
        string support = Path.Combine(Root, "Users", "someone", "Library", "Application Support");

        AppPaths.Under(support, linuxNaming: false).DataDirectory.ShouldBe(Path.Combine(support, AppIdentity.ProductFolderName));
    }

    [Fact]
    public void A_mac_keeps_its_data_in_application_support_and_never_in_documents()
    {
        string home = Path.Combine(Root, "Users", "someone");

        AppPaths.ApplicationSupport(home).ShouldBe(Path.Combine(home, "Library", "Application Support"));
        Should.Throw<InvalidOperationException>(() => AppPaths.Under(AppPaths.ApplicationSupport(string.Empty), linuxNaming: false));
    }

    [Fact]
    public void Only_linux_and_windows_take_dotnets_own_answer_which_is_documents_in_a_mac_catalyst_app()
    {
        string home = Path.Combine(Root, "Users", "someone");
        string documents = Path.Combine(home, "Documents");

        AppPaths.AppData(isLinuxOrWindows: false, home, documents).ShouldBe(Path.Combine(home, "Library", "Application Support"));
        AppPaths.AppData(isLinuxOrWindows: true, home, "/share").ShouldBe("/share");
    }

    [Fact]
    public void This_mac_resolves_to_application_support()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "The folder of a Mac.");
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        AppPaths.ForThisMachine().DataDirectory.ShouldBe(Path.Combine(home, "Library", "Application Support", AppIdentity.ProductFolderName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative/folder")]
    public void Refuses_to_fall_back_to_the_working_directory_when_the_os_reports_no_folder(string reported)
    {
        Should.Throw<InvalidOperationException>(() => AppPaths.Under(reported, linuxNaming: true));
    }

    [Fact]
    public void Resolves_a_rooted_folder_on_this_machine()
    {
        Path.IsPathFullyQualified(AppPaths.ForThisMachine().DataDirectory).ShouldBeTrue();
    }

    [Fact]
    public void Everything_the_engine_keeps_is_under_the_data_folder_where_the_brief_puts_it()
    {
        const string Thread = "0193a6f0c0de7000a000000000000001";
        AppPaths paths = AppPaths.Under(Path.Combine(Root, "share"), linuxNaming: true);
        string data = Path.Combine(Root, "share", AppIdentity.DataFolderName);

        paths.DatabaseFile.ShouldBe(Path.Combine(data, "saffron.db"));
        paths.ScratchRoot.ShouldBe(Path.Combine(data, "scratch"));
        paths.ProviderRoot.ShouldBe(Path.Combine(data, "provider"));
        paths.ScratchDirectory(Thread).ShouldBe(Path.Combine(data, "scratch", Thread));
        paths.ProviderDirectory("some-provider").ShouldBe(Path.Combine(data, "provider", "some-provider"));
        paths.ProviderStateDirectory("some-provider", Thread).ShouldBe(Path.Combine(data, "provider", "some-provider", "threads", Thread));
        paths.BlobRoot.ShouldBe(Path.Combine(data, "blobs"));
        paths.BlobDirectory(Thread).ShouldBe(Path.Combine(data, "blobs", Thread));
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("../elsewhere")]
    [InlineData("a/b")]
    [InlineData("Upper")]
    [InlineData("with space")]
    public void An_id_that_could_step_outside_its_folder_is_refused(string id)
    {
        AppPaths paths = AppPaths.Under(Path.Combine(Root, "share"), linuxNaming: true);

        Should.Throw<ArgumentException>(() => paths.ScratchDirectory(id));
        Should.Throw<ArgumentException>(() => paths.ProviderDirectory(id));
        Should.Throw<ArgumentException>(() => paths.ProviderStateDirectory("some-provider", id));
        Should.Throw<ArgumentException>(() => paths.ProviderStateDirectory(id, "0193a6f0c0de7000a000000000000001"));
        Should.Throw<ArgumentException>(() => paths.BlobDirectory(id));
        Should.Throw<ArgumentException>(() => paths.WorktreeDirectory(id, "0193a6f0c0de7000a000000000000001"));
        Should.Throw<ArgumentException>(() => paths.WorktreeDirectory("0193a6f0c0de7000a000000000000002", id));
        Should.Throw<ArgumentException>(() => paths.SnapshotDirectory(id));
    }

    [Fact]
    public void A_worktree_is_under_the_data_folder_in_its_projects_folder_named_after_its_thread()
    {
        const string Project = "0193a6f0c0de7000a000000000000002";
        const string Thread = "0193a6f0c0de7000a000000000000001";
        AppPaths paths = AppPaths.Under(Path.Combine(Root, "share"), linuxNaming: true);
        string data = Path.Combine(Root, "share", AppIdentity.DataFolderName);

        paths.WorktreeRoot.ShouldBe(Path.Combine(data, "worktrees"));
        paths.WorktreeDirectory(Project, Thread).ShouldBe(Path.Combine(data, "worktrees", Project, Thread));
    }

    [Fact]
    public void A_threads_snapshots_are_one_folder_under_the_data_folder_named_after_the_thread()
    {
        const string Thread = "0193a6f0c0de7000a000000000000001";
        AppPaths paths = AppPaths.Under(Path.Combine(Root, "share"), linuxNaming: true);
        string data = Path.Combine(Root, "share", AppIdentity.DataFolderName);

        paths.SnapshotRoot.ShouldBe(Path.Combine(data, "snapshots"));
        paths.SnapshotDirectory(Thread).ShouldBe(Path.Combine(data, "snapshots", Thread));
    }

    /// <summary>Feature 0055, AC-14.</summary>
    [Fact]
    public void A_threads_kept_tmp_is_one_folder_under_the_data_folder_named_after_the_thread()
    {
        const string Thread = "0193a6f0c0de7000a000000000000001";
        AppPaths paths = AppPaths.Under(Path.Combine(Root, "share"), linuxNaming: true);
        string data = Path.Combine(Root, "share", AppIdentity.DataFolderName);

        (paths.TemporaryRoot, paths.TemporaryDirectory(Thread)).ShouldBe((Path.Combine(data, "tmp"), Path.Combine(data, "tmp", Thread)));
        Should.Throw<ArgumentException>(() => paths.TemporaryDirectory("../elsewhere"));
    }
}
