using Saffron.Contracts.Connections;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Issue #86, AC-37 to AC-41: which arguments are settings, and what stays when the value goes.</summary>
public sealed class CommandSettingsTests
{
    private const string Key = "made-up-value-86aa";

    private static CommandSetting Only(string command, params string[] arguments) => CommandSettings.In(command, arguments).ShouldHaveSingleItem();

    [Theory]
    [InlineData("TOKEN=" + Key, "TOKEN")]
    [InlineData("_a1=" + Key, "_a1")]
    [InlineData("UV_PUBLISH_TOKEN=" + Key, "UV_PUBLISH_TOKEN")]
    public void A_name_and_a_value_are_a_setting(string argument, string name)
    {
        CommandSetting setting = Only("npx", "-y", "pkg", argument);

        (setting.Name, setting.First, setting.Place, setting.WithoutValue.Count, setting.OptionBefore).ShouldBe((name, 2, 2, 0, null));
        setting.ValueIn(["-y", "pkg", argument]).ShouldBe(Key);
        setting.IsRefused.ShouldBe(name.StartsWith("UV", StringComparison.Ordinal));
        setting.ToString().ShouldNotBeNull().ShouldNotContain(name);
    }

    [Theory]
    [InlineData("--opt=x")]
    [InlineData("-e=x")]
    [InlineData("TOKEN=")]
    [InlineData("TOKEN===")]
    [InlineData("TOKEN=\"\"")]
    [InlineData("TOKEN='='")]
    [InlineData("a2V5LW9mLXNvbWVib2R5==")]
    [InlineData("1A=x")]
    [InlineData("a-b=x")]
    [InlineData("https://x/?a=b")]
    [InlineData("=x")]
    [InlineData("x")]
    [InlineData("Ä=x")]
    public void What_only_looks_a_little_like_one_is_none(string argument) => CommandSettings.In("npx", [argument]).ShouldBeEmpty();

    [Theory]
    [InlineData("A=\"b c\"", true, "b c")]
    [InlineData("A='b\"c'", true, "b\"c")]
    [InlineData("A=\"b", false, "\"b")]
    [InlineData("A=\"b\"c\"", false, "\"b\"c\"")]
    [InlineData("A=\"", false, "\"")]
    [InlineData("A=b=c", false, "b=c")]
    public void One_pair_of_quotes_around_the_whole_value_is_not_part_of_it(string argument, bool isQuoted, string value)
    {
        CommandSetting setting = Only("npx", argument);

        (setting.IsQuoted, setting.ValueIn([argument])).ShouldBe((isQuoted, value));
        CommandSettings.In("npx", [argument], quotes: false).ShouldHaveSingleItem().ValueIn([argument]).ShouldBe(argument[2..]);
    }

    [Theory]
    [InlineData("  A=x")]
    [InlineData("\t\u00a0A=x")]
    [InlineData("\u200bA=x")]
    [InlineData("\"A=x\"")]
    [InlineData(" 'A=x' ")]
    [InlineData("\"A=x\",")]
    [InlineData("'\"A=x\"'")]
    [InlineData("A='x'  ")]
    [InlineData("A=\"x\",")]
    public void What_stands_around_a_setting_is_no_part_of_it(string argument)
    {
        CommandSetting setting = Only("npx", argument);
        (setting.Name, setting.ValueIn([argument])).ShouldBe(("A", "x"));
    }

    [Theory]
    [InlineData("\"A=x", "x")]
    [InlineData("\"A=\"x\"\"", "\"x\"\"")]
    [InlineData("A=x ", "x ")]
    public void A_quote_that_is_not_closed_hides_none(string argument, string value) => Only("npx", argument).ValueIn([argument]).ShouldBe(value);

    [Theory]
    [InlineData("-e \"A=x\"", "-e|A")]
    [InlineData("--env \"A=x\",", "--env|A")]
    [InlineData("--env='A=x'", "--env=A")]
    [InlineData("-e\"A=x\"", "-eA")]
    [InlineData("-e A=\"x\"", "-e|A")]
    [InlineData("\"-e A=x\"", "-e|A")]
    [InlineData("--env=\"A\"=x", "--env=A")]
    [InlineData("-e=A=x", "-e=A")]
    [InlineData("-e='A=x'", "-e=A")]
    public void Quotes_after_dockers_option_are_no_part_of_it(string argument, string kept)
    {
        CommandSetting setting = Only("docker", "run", argument);
        (setting.Name, setting.ValueIn(["run", argument]), string.Join('|', setting.WithoutValue)).ShouldBe(("A", "x", kept));
    }

    [Fact]
    public void Dockers_own_words_are_known_however_they_stand()
    {
        string[] arguments = ["  run", "\"-e\",", "\"A=1\",", "  -eB=2", "\"--env=C=3\"", "-e\tD=4"];
        IReadOnlyList<CommandSetting> found = CommandSettings.In("docker", arguments);

        found.Select(setting => (setting.Name, setting.First, string.Join('|', setting.WithoutValue), setting.ValueIn(arguments))).ShouldBe(
            [("A", 1, "\"-e\",|A", "1"), ("B", 3, "-eB", "2"), ("C", 4, "--env=C", "3"), ("D", 5, "-e|D", "4")]);
    }

    [Theory]
    [InlineData("docker")]
    [InlineData("/usr/bin/docker")]
    [InlineData("podman")]
    public void Docker_is_told_the_name_alone(string command)
    {
        string[] arguments = ["run", "-i", "-e", "A=1", "--env", "B=2", "-eC=3", "--env=D=4", "-e E=5", "--label", "F=6", "img"];
        IReadOnlyList<CommandSetting> found = CommandSettings.In(command, arguments);

        found.Select(setting => (setting.Name, setting.First, setting.Place, string.Join('|', setting.WithoutValue), setting.OptionBefore, setting.ValueIn(arguments))).ShouldBe(
        [
            ("A", 2, 3, "-e|A", null, "1"),
            ("B", 4, 5, "--env|B", null, "2"),
            ("C", 6, 6, "-eC", null, "3"),
            ("D", 7, 7, "--env=D", null, "4"),
            ("E", 8, 8, "-e|E", null, "5"),
            ("F", 10, 10, "", "--label", "6"),
        ]);
    }

    [Theory]
    [InlineData("docker", "container run -e A=1", 1)]
    [InlineData("env", "X=1 docker run -e A=1", 2)]
    [InlineData("docker", "exec -e A=1", 0)]
    [InlineData("npx", "run -e A=1", 0)]
    public void Only_a_container_that_is_run_takes_them_so(string command, string arguments, int expected)
    {
        IReadOnlyList<CommandSetting> found = CommandSettings.In(command, arguments.Split(' '));

        found[^1].WithoutValue.ShouldBe(expected == 0 ? [] : ["-e", "A"]);
        found[^1].OptionBefore.ShouldBe(expected == 0 ? "-e" : null);
        found.Count.ShouldBe(Math.Max(1, expected));
    }

    [Theory]
    [InlineData("exec", "-eA=1")]
    [InlineData("run", "-e")]
    [InlineData("run", "-e", "A")]
    [InlineData("run", "-e ")]
    [InlineData("run", "--entrypoint=x")]
    [InlineData("run", "--env-file=x")]
    public void An_option_without_one_is_none(params string[] arguments) => CommandSettings.In("docker", arguments).ShouldBeEmpty();
}
