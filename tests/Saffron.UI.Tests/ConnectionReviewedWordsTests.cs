using Saffron.Contracts.Connections;
using Saffron.Contracts.Fakes;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The sentences that say what an answer risks, word for word as infosec has them (docs/reviews/0003-infosec-the-words-of-0047-round-a.md). A change here is
/// theirs to look at again, and the owner's where it says less.
/// </summary>
public sealed class ConnectionReviewedWordsTests
{
    /// <summary>Row 1.</summary>
    [Fact]
    public void What_an_accepted_program_can_reach() =>
        string.Join('\n', (string[])[ConnectionWords.ProgramReachTitle, .. ConnectionWords.ProgramReachPoints, ConnectionWords.ProgramReachEnd]).ShouldBe(
            """
            What you accept runs as you. It can:
            reach your files, your SSH keys and your Claude login
            while your keychain is unlocked, reach your Claude and GitHub tokens and the keys of your other connections
            change your connections file and Saffron's records
            steer an agent with what its tools say, for example into using your other connections
            Saffron can't tell whether it is safe, or notice if the program itself changes.
            """.ReplaceLineEndings("\n"));

    /// <summary>Row 2: "stays there" as a heading can read as "it goes nowhere else".</summary>
    [Fact]
    public void What_a_site_gets() =>
        string.Join('\n', (string[])[ConnectionWords.SiteReachTitle, .. ConnectionWords.SiteReachPoints, ConnectionWords.SiteReachEnd]).ShouldBe(
            """
            What an agent sends to a web server goes to its site, and is kept by its owner's rules.
            The project's author chose the site, and an agent working in the project can propose another.
            The site sees your IP address and when Saffron connects.
            A tool you set to Allow sends without showing you what.
            What its tools say can steer an agent, for example into using your other connections.
            Saffron can't tell who runs a site, or notice if that changes.
            """.ReplaceLineEndings("\n"));

    /// <summary>Rows 6 to 9 and 25.</summary>
    [Fact]
    public void What_the_add_form_and_what_is_left_over_say() =>
        ((string[])[
            ConnectionSentences.SettingInFront, ConnectionSentences.SettingFound, ConnectionSentences.RefusedSetting(canLeave: true), ConnectionSentences.RefusedSetting(canLeave: false),
            ConnectionSentences.AddWebText, ConnectionSentences.LeftOverText,
        ]).ShouldBe(
        [
            "Looks like a setting for the server. Keep it in the keychain, or take it out if the server doesn't need it.",
            "Looks like a setting. Left as an argument, it is saved in your connections file as plain text. If it is a key, keep it in the keychain.",
            "A name that can change how programs load or whom they talk to, so Saffron gives a server no value of it. Left as an argument, it is saved in your connections file as plain text. If it is a key, take it out.",
            "A name that can change how programs load or whom they talk to, so Saffron gives a server no value of it. Take it out.",
            "Saffron connects to this server now, so that its tools can be listed. No agent has it until you pick one. The site sees your IP address and when Saffron connects.",
            "Their connection is gone, or Saffron couldn't delete them. They are given to nothing.",
        ]);

    /// <summary>Row 12.</summary>
    [Fact]
    public void What_another_command_does() =>
        ((string[])[ConnectionSentences.CommandChangeText, .. ConnectionSentences.CommandChangePoints]).ShouldBe(
        [
            "Saving this makes it another program:", "Its server ends.", "Each tool on Allow asks once before that counts again.", "Its values wait until you say it may have them.",
            "A project's folder has to be allowed again.",
        ]);

    /// <summary>Rows 16 to 18 and 20: what is asked of a file that was accepted before, and of a program.</summary>
    [Fact]
    public void What_a_projects_file_is_said_of() =>
        ((string[])[ConnectionSentences.ChangedSince, ConnectionSentences.Before, ConnectionSentences.NameOnly, ConnectionSentences.FetchesThis, ConnectionSentences.FetchesUnknown]).ShouldBe(
        [
            "You accepted this file before, and it has changed since. What it lists now needs a new answer, and runs only after that.",
            "Before, as you accepted it",
            "The command is a name only. Looked for on your PATH, it is this program now:",
            "It fetches this from the network when it starts, and runs it. Whoever publishes it can change what it does later. This file stays the same then, so Saffron wouldn't ask you again.",
            "It fetches code from the network when it starts, and runs it. Saffron can't tell what is fetched. That can change later while this file stays the same, so Saffron wouldn't ask you again.",
        ]);

    /// <summary>Rows 20, 22 and 23: the facts the owner required wherever a key is taken in (ADR 0083, amendment 4).</summary>
    [Fact]
    public void What_is_said_over_the_servers_of_an_imported_file()
    {
        ConnectionSentences.ImportReachPoints.ShouldBe(
        [
            "Values from the file go to your keychain, and each is given only to its own server, which can pass it on.",
            "If a server repeats one in an answer, it is kept in the thread and sent to your model's provider, such as Anthropic.",
            "Other programs of yours, such as your other servers, can normally read them while your keychain is unlocked or the server runs.",
        ]);
        ConnectionSentences.ImportFetchesThis.ShouldBe("It fetches this from the network when it starts, and runs it. Whoever publishes it can change what it does later, and Saffron wouldn't ask you.");
        ConnectionSentences.ImportFixedVersion.ShouldEndWith("Saffron wouldn't ask you then, and a fixed version doesn't mean that it is safe.");
    }

    /// <summary>Rows 32 and 33: the last sentence stays whether or not the hosts are the same, and that nothing is said of the access is in the part that doesn't scroll.</summary>
    [Fact]
    public void Who_gets_the_access()
    {
        string Said(ConnectionSignInQuestion question)
        {
            DialogRequest dialog = SignInDialog.For(question, "docs", isUsers: true);
            return string.Concat((question.HostsDiffer ? dialog.Warnings[0] : dialog.Body).Select(run => run.Text));
        }

        const string Listed = "docs.example.com will be able to act as you at accounts.example.com. It asks for what is listed here. Saffron can't check that the two belong together.";
        Said(SignInRows.Question).ShouldBe(Listed);
        Said(SignInRows.Question with { HostsDiffer = false }).ShouldBe(Listed);
        Said(SignInRows.Question with { Scopes = [], Page = new ConnectionSite("login.example.net") }).ShouldBe(
            "docs.example.com will be able to act as you at accounts.example.com, or at login.example.net, whose page opens. The service doesn't say what the access allows. Saffron can't check that they belong together.");
    }
}
