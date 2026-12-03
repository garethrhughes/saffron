using Saffron.Contracts.Hosting;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Tests;

/// <summary>
/// ADR 0044: one build channel, compiled in, names everything an installed build and a dev build must not share. The
/// default channel keeps the names a release always had; any other channel adds its own word to each.
/// </summary>
public sealed class AppIdentityTests
{
    [Fact]
    public void The_data_folder_the_keychain_service_and_the_socket_folder_are_the_channel()
    {
        AppIdentity.DataFolderName.ShouldBe(AppIdentity.Channel);
        AppIdentity.SecretService.ShouldBe(AppIdentity.Channel);
        AppIdentity.RuntimeFolderName.ShouldBe(AppIdentity.Channel);
    }

    [Fact]
    public void Worktree_branches_and_their_lock_reason_carry_the_channel_so_clean_up_knows_its_own()
    {
        AppIdentity.WorktreeLockReason.ShouldBe(AppIdentity.Channel);
        AppIdentity.BranchPrefix.ShouldBe(AppIdentity.Channel + "/");
    }

    [Fact]
    public void The_global_definitions_folder_is_the_channel_with_a_dot_and_a_projects_own_folder_never_changes()
    {
        AppIdentity.GlobalFolderName.ShouldBe("." + AppIdentity.Channel);
        AppIdentity.ProjectFolderName.ShouldBe(".saffron");
    }

    /// <summary>What each channel this repository builds must be called; run under Release or -p:SaffronChannel= to check the others.</summary>
    private static readonly Dictionary<string, (string ApplicationId, string DisplayName)> Expected = new(StringComparer.Ordinal)
    {
        ["saffron"] = ("dev.saffron.app", "Saffron"),
        ["saffron-dev"] = ("dev.saffron.app.dev", "Saffron Dev"),
        ["saffron-beta"] = ("dev.saffron.app.beta", "Saffron Beta"),
    };

    [Fact]
    public void The_default_channel_keeps_the_names_a_release_always_had_and_another_adds_its_word()
    {
        (string applicationId, string displayName) = Expected[AppIdentity.Channel];

        AppIdentity.ApplicationId.ShouldBe(applicationId);
        AppIdentity.DisplayName.ShouldBe(displayName);
    }

    [Fact]
    public void A_data_folder_on_macos_and_windows_is_the_display_name()
    {
        AppIdentity.ProductFolderName.ShouldBe(AppIdentity.DisplayName);
    }
}
