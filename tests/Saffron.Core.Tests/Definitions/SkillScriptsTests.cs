using System.Text;
using Saffron.Core.Definitions;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>Feature 0012, section 8: the Safety setting in SKILL.md, and which of a skill's files are code.</summary>
public sealed class SkillScriptsTests
{
    private static readonly YamlDotNetReader Yaml = new();

    [Fact]
    public void A_skill_with_no_scripts_line_asks_before_its_scripts_run()
    {
        SkillParser.Parse(Yaml, "caveman", "---\nname: caveman\ndescription: Talk less.\n---\nB\n").AsksBeforeScripts.ShouldBeTrue();
    }

    [Fact]
    public void Scripts_ask_asks()
    {
        SkillParser.Parse(Yaml, "caveman", "---\nname: caveman\ndescription: d\nscripts: ask\n---\nB\n").AsksBeforeScripts.ShouldBeTrue();
    }

    [Fact]
    public void Scripts_run_does_not_ask()
    {
        SkillParser.Parse(Yaml, "caveman", "---\nname: caveman\ndescription: d\nscripts: run\n---\nB\n").AsksBeforeScripts.ShouldBeFalse();
    }

    [Fact]
    public void Another_value_is_a_problem_on_its_line()
    {
        DefinitionFormatException problem = Should.Throw<DefinitionFormatException>(() => SkillParser.Parse(Yaml, "caveman", "---\nname: caveman\ndescription: d\nscripts: maybe\n---\nB\n"));

        problem.Line.ShouldBe(4);
        problem.Message.ShouldBe("scripts is ask or run.");
    }

    [Theory]
    [InlineData("scripts/count.py", "print(1)\n")]
    [InlineData("run.sh", "echo\n")]
    [InlineData("tool", "#!/bin/sh\necho\n")]
    [InlineData("bin/x.JS", "1\n")]
    public void A_script_is_code(string path, string text)
    {
        SkillScripts.IsCode(path, Encoding.UTF8.GetBytes(text)).ShouldBeTrue();
    }

    [Fact]
    public void A_native_binary_is_code()
    {
        SkillScripts.IsCode("tool", [0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1]).ShouldBeTrue();
    }

    [Theory]
    [InlineData("SKILL.md")]
    [InlineData("references/levels.md")]
    [InlineData("notes.txt")]
    [InlineData("data.json")]
    public void Markdown_text_and_data_are_not_code(string path)
    {
        SkillScripts.IsCode(path, Encoding.UTF8.GetBytes("plain words\n")).ShouldBeFalse();
    }
}
