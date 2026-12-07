using Saffron.Contracts.Windowing;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// R-056 (owner's answer, 2026-12-03, option b; ADR 0046): where AppArmor keeps bwrap out of user namespaces, the user is told
/// once, in the window's dialog (frame Dialogs), what is wrong and the two ways to fix it.
/// </summary>
public sealed class MachineNoticeTests
{
    private const string Profile = "/opt/Saffron/apparmor/saffron-bwrap";

    private static readonly MachineNotice Notice = new(MachineNoticeKind.UserNamespacesRestricted, Profile);

    private static string Text(IReadOnlyList<DialogRun> runs) => string.Concat(runs.Select(run => run.Text));

    private static WorkspaceViewModel Create(Harness harness, IClipboardWriter? clipboard = null) =>
        new(harness.World.Workspace, harness.Services, harness.Folders) { Clipboard = clipboard };

    [Fact]
    public async Task The_notice_names_the_cause_and_both_fixes_with_the_exact_commands_in_mono()
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Activate());

        harness.World.Workspace.Publish(new MachineNoticeChanged(Notice));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        DialogRequest dialog = harness.Dialogs.Current!;
        dialog.Title.ShouldBe("Agents can't run commands on this computer");
        string body = Text(dialog.Body);
        body.ShouldContain("AppArmor");
        body.ShouldContain("Ubuntu 24.04");
        body.ShouldContain("Ubuntu 24.10 or later");
        body.ShouldContain("The file tools still work");
        dialog.Body.Where(run => run.Style == DialogRunStyle.Mono).Select(run => run.Text).ShouldBe(
        [
            "sudo install -m 644 '/opt/Saffron/apparmor/saffron-bwrap' /etc/apparmor.d/saffron-bwrap\nsudo apparmor_parser -r /etc/apparmor.d/saffron-bwrap",
        ]);
    }

    [Fact]
    public async Task Closing_the_notice_dismisses_it_for_good()
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Activate());
        harness.World.Workspace.Publish(new MachineNoticeChanged(Notice));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        harness.Ui.Post(() => harness.Dialogs.Choose(harness.Dialogs.Current!.CancelButton));
        await harness.Ui.Until(() => harness.World.Workspace.DismissedNotices.Count > 0);

        harness.World.Workspace.DismissedNotices.ShouldBe([MachineNoticeKind.UserNamespacesRestricted]);
    }

    [Fact]
    public async Task Copy_commands_puts_the_commands_on_the_clipboard_and_dismisses_the_notice()
    {
        using Harness harness = new();
        RecordingClipboard clipboard = new();
        using WorkspaceViewModel workspace = Create(harness, clipboard);
        harness.Ui.Post(() => workspace.Activate());
        harness.World.Workspace.Publish(new MachineNoticeChanged(Notice));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        DialogRequest dialog = harness.Dialogs.Current!;
        dialog.Buttons.Select(button => button.Text).ShouldBe(["Copy commands", "OK"]);
        harness.Ui.Post(() => harness.Dialogs.Choose(0));
        await harness.Ui.Until(() => harness.World.Workspace.DismissedNotices.Count > 0);

        clipboard.Text.ShouldBe("sudo install -m 644 '/opt/Saffron/apparmor/saffron-bwrap' /etc/apparmor.d/saffron-bwrap\nsudo apparmor_parser -r /etc/apparmor.d/saffron-bwrap");
    }

    [Fact]
    public void A_path_with_a_quote_is_quoted_for_the_shell()
    {
        WorkspaceNotices.InstallCommands("/home/o'brien/Saffron.AppImage/apparmor/saffron-bwrap").ShouldStartWith(
            "sudo install -m 644 '/home/o'\\''brien/Saffron.AppImage/apparmor/saffron-bwrap' /etc/apparmor.d/saffron-bwrap\n");
    }

    [Fact]
    public async Task A_build_without_the_profile_names_only_the_upgrade_and_the_deb()
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Activate());

        harness.World.Workspace.Publish(new MachineNoticeChanged(Notice with { ProfileFile = null }));
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        DialogRequest dialog = harness.Dialogs.Current!;
        dialog.Body.ShouldNotContain(run => run.Style == DialogRunStyle.Mono);
        dialog.Buttons.Select(button => button.Text).ShouldBe(["OK"]);
        Text(dialog.Body).ShouldContain("Ubuntu 24.10 or later");
    }

    [Fact]
    public async Task A_notice_already_there_when_the_window_opens_is_shown()
    {
        using Harness harness = new();
        harness.World.Workspace.Publish(new WorkspaceReset(harness.World.Workspace.Snapshot with { Notice = Notice }));
        using WorkspaceViewModel workspace = Create(harness);

        harness.Ui.Post(() => workspace.Activate());
        await harness.Ui.Until(() => harness.Dialogs.Current is not null);

        harness.Dialogs.Current!.Title.ShouldBe("Agents can't run commands on this computer");
    }

    private sealed class RecordingClipboard : IClipboardWriter
    {
        public string? Text { get; private set; }

        public void SetText(string text) => Text = text;
    }
}
