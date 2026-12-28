using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Fakes;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0047, round D (SettingsSandbox; D-S14, D-S17): what Settings, Sandbox draws, and that Providers has none of it.</summary>
public sealed class SandboxPageTests
{
    private readonly TestDispatcher _ui = new();

    private async Task<SandboxView> PageAsync()
    {
        PopoverHeightTests.Prepare();
        SandboxSettingsViewModel page = new(new RegistryAccessViewModel(new FakeRegistrySettings(), _ui), new ToolchainFoldersViewModel(new FakeToolchainSettings(), _ui));
        await _ui.RunAsync(page.RefreshAsync);
        return _ui.Run(() => new SandboxView { BindingContext = page });
    }

    private T[] Of<T>(Element root) => _ui.Run(() => ((IVisualTreeElement)root).GetVisualTreeDescendants().OfType<T>().ToArray());

    /// <summary>D-S14: the page's one switch says what it is for, and its state; nothing on the page turns the sandbox off.</summary>
    [Fact]
    public async Task Its_one_switch_is_the_registries_and_its_buttons_only_add_and_remove()
    {
        SandboxView page = await PageAsync();

        Of<ContentButton>(page).Select(button => (button.Variant, SemanticProperties.GetDescription(button), SemanticProperties.GetHint(button)))
            .ShouldBe([(ButtonVariant.Switch, "Let commands reach package registries", "On")]);
        Of<Button>(page).Select(button => SemanticProperties.GetDescription(button)).ShouldBe(
            ["Remove registry.npmjs.org", "Remove api.nuget.org", "Add registry", "Remove ~/.dotnet", "Remove ~/.ssh", "Add folder"]);
        Of<Entry>(page).Select(field => SemanticProperties.GetDescription(field)).ShouldBe(["A registry to add", "A folder to add"]);
    }

    [Fact]
    public async Task The_switch_works_from_the_keyboard_and_keeps_the_hosts()
    {
        SandboxView page = await PageAsync();
        ContentButton toggle = Of<ContentButton>(page).Single();

        _ui.Post(toggle.ActivateFromKeyboard);
        await _ui.Until(() => SemanticProperties.GetHint(toggle) == "Off");

        Of<Button>(page).Select(button => SemanticProperties.GetDescription(button)).ShouldContain("Remove api.nuget.org");
    }

    [Fact]
    public async Task A_refused_folder_says_why_under_its_name()
    {
        SandboxView page = await PageAsync();

        Of<Label>(page).Select(label => label.Text).ShouldContain("Refused: it is, or leads into, ~/.ssh, which commands never see.");
    }

    /// <summary>D-S17: there is one place to change each setting.</summary>
    [Fact]
    public async Task Providers_has_neither_card()
    {
        PopoverHeightTests.Prepare();
        using Harness harness = new(Fixtures.Create(Fixtures.Providers)!);
        SettingsViewModel settings = new(harness.Providers, sandbox: new SandboxSettingsViewModel(new RegistryAccessViewModel(new FakeRegistrySettings(), harness.Ui), new ToolchainFoldersViewModel(new FakeToolchainSettings(), harness.Ui)));
        await harness.Ui.RunAsync(settings.RefreshAsync);

        string[] said = harness.Ui.Run(() => ((IVisualTreeElement)new ProvidersView { BindingContext = settings }).GetVisualTreeDescendants().OfType<Label>().Select(label => label.Text ?? string.Empty).ToArray());

        said.ShouldNotBeEmpty();
        said.ShouldNotContain(text => text.Contains("registr", StringComparison.OrdinalIgnoreCase) || text.Contains("FOLDERS COMMANDS", StringComparison.Ordinal));
    }
}
