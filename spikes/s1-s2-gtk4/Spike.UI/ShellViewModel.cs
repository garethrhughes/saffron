using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Spike.UI;

/// <summary>Fixture content from the Main frame, bound with compiled bindings (x:DataType).</summary>
public sealed class ShellViewModel : INotifyPropertyChanged
{
    string _threadTitle = "Model calls behind a Provider";

    public event PropertyChangedEventHandler? PropertyChanged;

    public string ThreadTitle
    {
        get => _threadTitle;
        set { _threadTitle = value; OnChanged(); }
    }

    public string ProjectPath => "~/Documents/saffron";
    public string Branch => "feat/provider-interface · worktree";
    public string ProviderName => "Anthropic";
    public string ProviderAuth => "Claude token";
    public IReadOnlyList<ScratchThread> ScratchThreads { get; } =
    [
        new("row:scratch-1", "Outline for the agents talk"),
        new("row:scratch-2", "Compare embedding models"),
    ];

    public IReadOnlyList<AgentRow> Agents { get; } =
    [
        new("architect", "opus"),
        new("developer", "sonnet"),
        new("reviewer", "sonnet"),
    ];

    void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed record AgentRow(string Name, string Model);

public sealed record ScratchThread(string DesignId, string Title);
