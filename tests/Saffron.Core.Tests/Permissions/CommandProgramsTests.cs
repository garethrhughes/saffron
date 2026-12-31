using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>Feature 0056, AC-10a: which programs a command starts, by its text alone, so that a no to one is known in another shape of it.</summary>
public sealed class CommandProgramsTests
{
    [Theory]
    [InlineData("dotnet test", "dotnet")]
    [InlineData("dotnet test ", "dotnet")]
    [InlineData("timeout 60 dotnet test", "dotnet")]
    [InlineData("timeout 5m dotnet test --no-build | tail -5", "dotnet,tail")]
    [InlineData("cd web && npm test", "npm")]
    [InlineData("/usr/bin/dotnet test", "dotnet")]
    [InlineData("./gradlew test", "gradle")]
    [InlineData("gradle test", "gradle")]
    [InlineData("'dotnet' test", "dotnet")]
    [InlineData("CI=1 NAME=\"a b\" dotnet test", "dotnet")]
    [InlineData("echo hi; true; pwd", "")]
    [InlineData("cat a; grep b c || wc -l", "cat,grep,wc")]
    [InlineData("python3.12 -m pytest", "python")]
    [InlineData("pytest", "python")]
    [InlineData("python3 -m ruff check", "python,ruff")]
    [InlineData("egrep a b", "grep")]
    [InlineData("yarn test", "npm")]
    [InlineData("npm run lint", "npm")]
    [InlineData("gmake check", "make")]
    [InlineData("find . -name a", "find")]
    [InlineData("rm -rf 'a b'", "rm")]
    public void A_commands_programs_are_read_past_what_only_leads_to_them(string command, string programs) =>
        CommandPrograms.Of(command).ShouldNotBeNull().Order(StringComparer.Ordinal).ShouldBe(programs.Split(',', StringSplitOptions.RemoveEmptyEntries));

    [Theory]
    [InlineData("bash -c 'dotnet test'")]
    [InlineData("sh check.sh")]
    [InlineData("env dotnet test")]
    [InlineData("/usr/bin/env dotnet test")]
    [InlineData("npx jest")]
    [InlineData("corepack yarn test")]
    [InlineData("cross-env CI=1 jest")]
    [InlineData("dotenv -- jest")]
    [InlineData("rtk dotnet test")]
    [InlineData("npm exec jest")]
    [InlineData("pnpm dlx jest")]
    [InlineData("xargs rm")]
    [InlineData("find . -name '*.cs' -exec rm '{}' +")]
    [InlineData("$RUN test")]
    [InlineData("dotnet $(cat what)")]
    [InlineData("(dotnet test)")]
    [InlineData("dot* test")]
    [InlineData("timeout -s KILL 5 dotnet test")]
    [InlineData("timeout 5 timeout 4 dotnet test")]
    [InlineData("nohup dotnet test")]
    [InlineData("sudo dotnet test")]
    [InlineData("exec dotnet test")]
    [InlineData("eval 'dotnet test'")]
    [InlineData("if true; then dotnet test; fi")]
    [InlineData("python3 -c 'import os'")]
    [InlineData("perl -we 'system(1)'")]
    [InlineData("node --eval=1")]
    [InlineData("awk 'BEGIN { system(1) }'")]
    [InlineData("dotnet test &")]
    [InlineData("dotnet test > out")]
    [InlineData("dotnet test\nrm a")]
    [InlineData("")]
    public void One_whose_programs_cant_be_told_says_so(string command) => CommandPrograms.Of(command).ShouldBeNull();
}
