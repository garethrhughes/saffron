using Microsoft.Extensions.Logging;
using Saffron.Platform.Linux.Links;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Links;

/// <summary>
/// What a link of a reply hands to the browser (feature 0041, AC-13): the canonical address it was given and nothing else, and no log line holds it. The
/// launcher itself needs a desktop, and no test may open a page.
/// </summary>
public sealed class Gtk4ReplyLinkOpenerTests
{
    private const string Canary = "https://example.com/canary-7f3a?q=caf%C3%A9&n=1#part";

    private readonly List<string> _launched = [];
    private readonly List<(int Id, string Line)> _log = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Gtk4ReplyLinkOpener Opener(bool opens = true) => new(new Lines(_log), address =>
    {
        _launched.Add(address);
        return Task.FromResult(opens);
    });

    [Theory]
    [InlineData(Canary)]
    [InlineData("http://localhost:5173/")]
    [InlineData("https://example.com")]
    [InlineData("https://xn--mnchen-3ya.example/a%20b")]
    [InlineData("https://example.com/a%2Fb/%7Euser")]
    public async Task The_string_it_was_given_is_the_one_it_hands_on(string address)
    {
        (await Opener().OpenAsync(address, Token)).ShouldBeTrue();

        _launched.ShouldBe([address]);
    }

    /// <summary>Each of these could be opened once it is written another way, or not at all: what the dialog showed is opened, so neither is.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("https://EXAMPLE.com/")]
    [InlineData("https://example.com:443/")]
    [InlineData("https://example.com/a/../b")]
    [InlineData("https://example.com/a b")]
    [InlineData("https://münchen.example/")]
    [InlineData("https://user@example.com/")]
    [InlineData("https://example.com\\@other.example/")]
    [InlineData(" https://example.com/")]
    [InlineData("https://example.com/\n")]
    [InlineData("file:///etc/passwd")]
    [InlineData("mailto:a@example.com")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.com/")]
    [InlineData("vscode://file/etc/passwd")]
    [InlineData("example.com")]
    [InlineData("/usr/bin/true")]
    [InlineData("--help")]
    public async Task What_is_not_its_own_canonical_form_is_refused(string address)
    {
        (await Opener().OpenAsync(address, Token)).ShouldBeFalse();

        _launched.ShouldBeEmpty();
        _log.Single().Line.ShouldContain("refused", Case.Insensitive);
    }

    /// <summary>infosec: no address in a log, on failure and refusal too.</summary>
    [Theory]
    [InlineData(Canary, true, "opened")]
    [InlineData(Canary, false, "failed")]
    [InlineData("https://CANARY-7f3a.example/canary-7f3a", true, "refused")]
    public async Task The_log_says_what_happened_and_never_the_address(string address, bool opens, string said)
    {
        (await Opener(opens).OpenAsync(address, Token)).ShouldBe(opens && said != "refused");

        string line = _log.Single().Line;
        line.ShouldContain(said, Case.Insensitive);
        line.ShouldNotContain("canary", Case.Insensitive);
        line.ShouldNotContain("example", Case.Insensitive);
        line.ShouldNotContain("http", Case.Insensitive);
    }

    [Fact]
    public async Task Without_a_window_nothing_is_opened()
    {
        (await new Gtk4ReplyLinkOpener(new Lines(_log), null).OpenAsync(Canary, Token)).ShouldBeFalse();

        _log.Single().Line.ShouldContain("failed");
    }

    private sealed class Lines(List<(int Id, string Line)> into) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        // The line, every value it was made of, and the exception: whatever a sink could write.
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            string values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? string.Join(' ', pairs.Select(pair => pair.Value)) : string.Empty;
            into.Add((eventId.Id, $"{formatter(state, exception)} {values} {exception}"));
        }
    }
}
