using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;

namespace Saffron.UI.Workspace;

/// <summary>
/// What a notice about this computer says (R-056, ADR 0046). It is the window's dialog (frame Dialogs), in its wider form for
/// the commands: the design has no notice of its own for a machine setting, and a dialog is the one place that is seen
/// once, whichever screen is open. The agent's refusal on the command's row is not changed.
/// </summary>
public static class WorkspaceNotices
{
    public const string NamespacesTitle = "Agents can't run commands on this computer";
    public const string CopyCommands = "Copy commands";
    public const string Ok = "OK";

    /// <summary>Where the .deb's postinst puts the profile, and where the commands put it.</summary>
    public const string InstalledProfile = "/etc/apparmor.d/saffron-bwrap";

    private const string Cause =
        "This computer's AppArmor keeps programs it has no profile for out of user namespaces, as Ubuntu 24.04 does, and "
        + "bubblewrap, which Saffron's command sandbox uses, needs one. The file tools still work.";

    /// <summary>The two commands that install and load the profile at <paramref name="profileFile"/>. They need the user's password.</summary>
    public static string InstallCommands(string profileFile)
    {
        ArgumentException.ThrowIfNullOrEmpty(profileFile);
        return $"sudo install -m 644 {ShellQuoted(profileFile)} {InstalledProfile}\nsudo apparmor_parser -r {InstalledProfile}";
    }

    /// <param name="canCopy">True when the window has a clipboard: the dialog then offers Copy commands.</param>
    public static DialogRequest DialogFor(MachineNotice notice, bool canCopy)
    {
        ArgumentNullException.ThrowIfNull(notice);
        if (notice.ProfileFile is not { Length: > 0 } profile)
        {
            return new DialogRequest(
                NamespacesTitle,
                [new DialogRun(Cause + "\n\nTo let commands run, install Saffron from its .deb, which adds an AppArmor profile for bubblewrap, "
                    + "or upgrade to Ubuntu 24.10 or later, which has one.")],
                [],
                [new DialogButton(Ok, DialogButtonKind.Raised)],
                FocusedButton: 0,
                CancelButton: 0,
                DialogWidth.Wide);
        }

        IReadOnlyList<DialogButton> buttons = canCopy
            ? [new DialogButton(CopyCommands, DialogButtonKind.Ghost), new DialogButton(Ok, DialogButtonKind.Raised)]
            : [new DialogButton(Ok, DialogButtonKind.Raised)];
        return new DialogRequest(
            NamespacesTitle,
            [
                new DialogRun(Cause + "\n\nTo let commands run, install Saffron's AppArmor profile for bubblewrap. Run this in a terminal; it asks for your password:\n"),
                new DialogRun(InstallCommands(profile), DialogRunStyle.Mono),
                new DialogRun("\n\nOr upgrade to Ubuntu 24.10 or later, which has a profile for bubblewrap. Saffron's .deb installs this profile itself."),
            ],
            [],
            buttons,
            FocusedButton: buttons.Count - 1,
            CancelButton: buttons.Count - 1,
            DialogWidth.Wide);
    }

    /// <summary>True when <paramref name="answer"/> to <see cref="DialogFor"/> was Copy commands.</summary>
    public static bool IsCopy(DialogRequest dialog, int answer)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        return answer >= 0 && answer < dialog.Buttons.Count && dialog.Buttons[answer].Text == CopyCommands;
    }

    /// <summary>One word for a POSIX shell: in single quotes, each single quote written as <c>'\''</c>.</summary>
    private static string ShellQuoted(string text) => "'" + text.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
}
