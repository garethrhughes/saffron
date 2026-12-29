using Saffron.Contracts.Sandbox;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0025, AC-1, as the Sandbox page has it (feature 0047, round D; DQ-234): the switch "Let commands reach package registries",
/// on by default, and the editable list; remove, add by name with the reason an entry is refused, and the switch turned off and
/// on. The engine is asked off the UI thread; its answer is applied on it.
/// </summary>
public sealed class RegistryAccessTests
{
    private static RegistryAccessViewModel Make(IRegistrySettings settings) => new(settings, new TestDispatcher());

    [Fact]
    public async Task Opening_the_page_shows_the_switch_on_and_each_entry_with_the_defaults_line()
    {
        RegistryAccessViewModel registries = Make(new FakeRegistries("registry.npmjs.org", "pypi.org"));

        await registries.RefreshAsync();

        (registries.IsOn, registries.IsDefaults, string.Join(",", registries.Entries.Select(item => item.Entry)))
            .ShouldBe((true, true, "registry.npmjs.org,pypi.org"));
    }

    [Fact]
    public async Task The_switch_says_its_name_and_state_to_assistive_technology()
    {
        RegistryAccessViewModel registries = Make(new FakeRegistries("pypi.org"));
        await registries.RefreshAsync();

        (registries.SwitchName, registries.StateText).ShouldBe(("Let commands reach package registries", "On"));
    }

    [Fact]
    public async Task Turning_it_off_saves_off_and_shows_it()
    {
        FakeRegistries settings = new("pypi.org");
        RegistryAccessViewModel registries = Make(settings);
        await registries.RefreshAsync();

        await registries.ToggleCommand.ExecuteAsync(null);

        (settings.SetTo, registries.IsOn, registries.StateText).ShouldBe((false, false, "Off"));
    }

    /// <summary>Feature 0047, D-S15: off keeps the hosts, at half strength.</summary>
    [Fact]
    public async Task Off_keeps_every_entry_listed_at_half_strength()
    {
        RegistryAccessViewModel registries = Make(new FakeRegistries("registry.npmjs.org", "pypi.org"));
        await registries.RefreshAsync();

        await registries.ToggleCommand.ExecuteAsync(null);

        registries.Entries.Select(item => (item.Entry, item.Strength)).ShouldBe([("registry.npmjs.org", 0.5), ("pypi.org", 0.5)]);
    }

    /// <summary>Feature 0047, round D, infosec's words: the line says what off means and never the state; the sentence is true of a run allowed the network too.</summary>
    [Fact]
    public void Its_sentences_are_the_confirmed_ones()
    {
        RegistryAccessViewModel registries = Make(new FakeRegistries());

        registries.SwitchDetail.ShouldBe("When this is off, new commands reach none of them, and a restore needs the network. One that is already running keeps them until it ends.");
        registries.Sentence.ShouldBe(
            "Agent commands and workflow checks can download packages from these hosts over HTTPS, through Saffron's own proxy, without asking for the network, and can send data to them too. Unless you allow a command the network, it can't reach anything else. An entry is a host name, or *. and a name for its subdomains. "
            + "Agents are told the names on this list, so they also go to the provider of the agent's model.");
    }

    [Fact]
    public async Task Remove_takes_the_entry_off_the_list()
    {
        FakeRegistries settings = new("registry.npmjs.org", "pypi.org");
        RegistryAccessViewModel registries = Make(settings);
        await registries.RefreshAsync();

        await registries.Entries[0].RemoveCommand.ExecuteAsync(null);

        (string.Join(",", settings.Removed), string.Join(",", registries.Entries.Select(item => item.Entry)), registries.IsDefaults).ShouldBe(("registry.npmjs.org", "pypi.org", false));
    }

    [Fact]
    public async Task Add_adds_the_typed_entry_and_clears_the_field()
    {
        FakeRegistries settings = new();
        RegistryAccessViewModel registries = Make(settings);
        registries.NewEntry = " *.example.org ";

        await registries.AddCommand.ExecuteAsync(null);

        (string.Join(",", settings.Added), registries.NewEntry, registries.HasProblem).ShouldBe(("*.example.org", string.Empty, false));
    }

    [Fact]
    public async Task A_refused_entry_says_why_and_keeps_what_was_typed()
    {
        FakeRegistries settings = new() { Problem = "Type a host name, without https://." };
        RegistryAccessViewModel registries = Make(settings);
        registries.NewEntry = "https://pypi.org";

        await registries.AddCommand.ExecuteAsync(null);

        (registries.Problem, registries.NewEntry).ShouldBe(("Type a host name, without https://.", "https://pypi.org"));
    }

    [Fact]
    public async Task An_empty_field_adds_nothing()
    {
        FakeRegistries settings = new();
        RegistryAccessViewModel registries = Make(settings);
        registries.NewEntry = "  ";

        await registries.AddCommand.ExecuteAsync(null);

        settings.Added.ShouldBeEmpty();
    }

    [Fact]
    public async Task With_no_entries_the_list_says_so()
    {
        RegistryAccessViewModel registries = Make(new FakeRegistries() { Changed = true });

        await registries.RefreshAsync();

        (registries.IsEmpty, registries.EmptyText).ShouldBe((true, "No registries: commands reach none, and a restore needs the network."));
    }

    [Fact]
    public async Task A_change_that_could_not_be_saved_says_so_and_keeps_the_list_shown()
    {
        FakeRegistries settings = new("pypi.org");
        RegistryAccessViewModel registries = Make(settings);
        await registries.RefreshAsync();
        settings.Fails = true;

        await registries.ToggleCommand.ExecuteAsync(null);

        (registries.Problem, registries.IsOn, registries.StateText, registries.Entries.Single().Strength).ShouldBe(("Couldn't save the change.", true, "On", 1d));
    }

    private sealed class FakeRegistries(params string[] entries) : IRegistrySettings
    {
        private readonly List<string> _entries = [.. entries];
        private bool _on = true;

        public List<string> Added { get; } = [];

        public List<string> Removed { get; } = [];

        public bool? SetTo { get; private set; }

        public string? Problem { get; init; }

        public bool Changed { get; set; }

        public bool Fails { get; set; }

        public Task<RegistrySettingsList> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(List(null));

        public Task<RegistrySettingsList> SetOnAsync(bool allowed, CancellationToken cancellationToken)
        {
            if (Fails)
            {
                return Task.FromException<RegistrySettingsList>(new InvalidOperationException("store"));
            }

            SetTo = allowed;
            _on = allowed;
            return Task.FromResult(List(null));
        }

        public Task<RegistrySettingsList> AddAsync(string entry, CancellationToken cancellationToken)
        {
            Added.Add(entry);
            if (Problem is not null)
            {
                return Task.FromResult(List(Problem));
            }

            Changed = true;
            _entries.Add(entry);
            return Task.FromResult(List(null));
        }

        public Task<RegistrySettingsList> RemoveAsync(string entry, CancellationToken cancellationToken)
        {
            Removed.Add(entry);
            Changed = true;
            _entries.Remove(entry);
            return Task.FromResult(List(null));
        }

        private RegistrySettingsList List(string? problem) => new(_on, [.. _entries], Defaults: !Changed, problem);
    }
}
