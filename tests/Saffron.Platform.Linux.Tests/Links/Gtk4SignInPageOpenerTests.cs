using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Core.Connections;
using Saffron.Platform.Linux.Links;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Links;

/// <summary>The page of a sign-in as it is handed to the browser (feature 0043, AC-10). No test opens one.</summary>
public sealed class Gtk4SignInPageOpenerTests
{
    private readonly List<string> _launched = [];
    private readonly Lines _log = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Gtk4SignInPageOpener Opener(bool opens = true) => new(_log, address =>
    {
        _launched.Add(address);
        return Task.FromResult(opens);
    });

    /// <summary>What a sign-in makes is in the form that is opened, whatever its service's names have in them.</summary>
    [Theory]
    [InlineData("https://accounts.example.org/authorize", "client 1", "https://notes.test/mcp?a=%2F&b='")]
    [InlineData("https://accounts.example.org:8443/a%20b?tenant=x%20y&z", "https://example.org/client.json", "https://notes.test/")]
    [InlineData("https://xn--mnchen-3ya.example/", "~!*()'<>\"^`{}|", "https://notes.test/mcp")]
    public async Task The_page_a_sign_in_makes_is_handed_on_as_it_is(string page, string client, string resource)
    {
        SignInRules.ReadAddress(page).ShouldNotBeNull();
        SecretText address = SignInRules.PageAddress(SignInRules.ReadAddress(page)!, client, new SignInSecrets(), "http://127.0.0.1:41234/callback", resource, ["read", "a:b/c", "\"[x]'"]).ShouldNotBeNull();

        (await Opener().OpenAsync(address, Token)).ShouldBeTrue();

        _launched.ShouldBe([address.Reveal()]);
        _log.All.Single().ShouldNotContain("example");
    }

    [Fact]
    public async Task A_page_of_8192_characters_is_opened_and_a_longer_one_isnt()
    {
        string most = "https://example.org/" + new string('a', SignInRules.MostPageCharacters - 20);

        (await Opener().OpenAsync(new SecretText(most), Token)).ShouldBeTrue();
        (await Opener().OpenAsync(new SecretText(most + "a"), Token)).ShouldBeFalse();

        _launched.ShouldBe([most]);
    }

    [Theory]
    [InlineData("http://canary.example/")]
    [InlineData("https://CANARY.example/")]
    [InlineData("https://canary.example/a b")]
    [InlineData("https://canary@example.org/")]
    [InlineData("file:///canary")]
    [InlineData("--canary")]
    [InlineData("")]
    public async Task Anything_else_is_refused_and_not_named(string address)
    {
        (await Opener().OpenAsync(new SecretText(address), Token)).ShouldBeFalse();

        _launched.ShouldBeEmpty();
        _log.All.Single().ShouldNotContain("canary", Case.Insensitive);
    }

    [Fact]
    public async Task Without_a_window_nothing_is_opened() =>
        (await new Gtk4SignInPageOpener(_log, null).OpenAsync(new SecretText("https://example.org/"), Token)).ShouldBeFalse();

    private sealed class Lines : ILogger
    {
        public List<string> All { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => All.Add($"{formatter(state, exception)} {exception}");
    }
}
