using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>Feature 0046, AC-20: the live run starts only with the one-time value its script made, and only once. No call is made here.</summary>
public sealed class LiveCheckerGateTests : IDisposable
{
    private const string Value = "0123456789abcdef0123456789abcdef";

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-gate-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string File => Path.Combine(_root, LiveCheckerGate.FileName);

    [Fact]
    public void The_value_opens_it_once()
    {
        System.IO.File.WriteAllText(File, Value);

        LiveCheckerGate.Opens(_root, Value).ShouldBeTrue();
        System.IO.File.Exists(File).ShouldBeFalse();
        LiveCheckerGate.Opens(_root, Value).ShouldBeFalse();
    }

    [Fact]
    public void Without_the_file_or_the_value_it_stays_shut()
    {
        LiveCheckerGate.Opens(_root, Value).ShouldBeFalse();
        LiveCheckerGate.Opens(null, Value).ShouldBeFalse();
        LiveCheckerGate.Opens(string.Empty, Value).ShouldBeFalse();
        LiveCheckerGate.Opens(Path.Combine(_root, "missing"), Value).ShouldBeFalse();
        System.IO.File.WriteAllText(File, Value);
        LiveCheckerGate.Opens(_root, null).ShouldBeFalse();
        LiveCheckerGate.Opens(_root, Value + "0").ShouldBeFalse();
    }

    /// <summary>An empty or short value is one anybody could leave lying about.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("0123456789abcdef0123456789abcde")]
    public void A_value_that_is_too_short_never_opens_it(string value)
    {
        System.IO.File.WriteAllText(File, value);

        LiveCheckerGate.Opens(_root, value).ShouldBeFalse();
    }
}
