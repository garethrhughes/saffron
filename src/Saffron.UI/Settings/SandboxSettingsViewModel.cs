namespace Saffron.UI.Settings;

/// <summary>
/// Settings, Sandbox (feature 0047, round D; SettingsSandbox, DQ-234): what commands can reach and read. The package registries and the folders, which stood on Providers
/// until this round; nothing here turns the sandbox off.
/// </summary>
public sealed class SandboxSettingsViewModel(RegistryAccessViewModel? registries, ToolchainFoldersViewModel? folders)
{
    public string Title { get; } = "Sandbox";

    public string Subtitle { get; } = "What commands can reach and read when agents and workflows run them.";

    /// <summary>Null when the head gives none.</summary>
    public RegistryAccessViewModel? Registries { get; } = registries;

    public bool HasRegistries => Registries is not null;

    /// <summary>Null when the head gives none.</summary>
    public ToolchainFoldersViewModel? Folders { get; } = folders;

    public bool HasFolders => Folders is not null;

    public Task RefreshAsync() => Task.WhenAll(Registries?.RefreshAsync() ?? Task.CompletedTask, Folders?.RefreshAsync() ?? Task.CompletedTask);
}
