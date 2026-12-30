using Saffron.Core.Commands;

namespace Saffron.Core.Threads;

/// <summary>PLACEHOLDER wording (feature 0055): the lines before a command's output that tell its agent of <c>/tmp</c>. Never on the user's row, never logged.</summary>
public static class TemporaryNotes
{
    private const string Emptied = "Saffron has replaced /tmp with an empty folder, so files left there are gone: ";

    public static string For(TemporaryNote note) => note switch
    {
        TemporaryNote.ReplacedNotEnded => Emptied + "something a command started may still have been running.",
        TemporaryNote.ReplacedTooMuch => Emptied + "it held more than 2 GiB or 100,000 files, or took too long to check.",
        TemporaryNote.ReplacedUnreadable => Emptied + "something in it could not be read.",
        TemporaryNote.InTheWay => "This command had an empty /tmp, and nothing it left there is kept: a folder commands can see here is at, in or around /tmp.",
        TemporaryNote.NotMade => "This command had an empty /tmp, and nothing it left there is kept: Saffron could not make the thread's own.",
        TemporaryNote.Network => "This command ran with the network, so it had an empty /tmp, and nothing it left there is kept.",
        _ => throw new ArgumentOutOfRangeException(nameof(note), note, null),
    };
}
