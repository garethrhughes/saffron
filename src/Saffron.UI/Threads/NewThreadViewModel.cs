using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Threads;

/// <summary>
/// The New thread screen (docs/design/WsNew.dc.html). No thread exists while it is open: the record is
/// created by the first send. The half-written task is saved as a draft, debounced, and flushed when the
/// form is left.
/// </summary>
public sealed partial class NewThreadViewModel : ObservableObject, IDisposable
{
    /// <summary>How long typing must pause before the draft is saved.</summary>
    public static readonly TimeSpan DraftDebounce = TimeSpan.FromMilliseconds(400);

    private readonly ThreadServices _services;
    private readonly IWorkspaceService _workspace;
    private readonly Lock _draftGate = new();
    private Subscription? _subscription;
    private ITimer? _draftTimer;
    private string? _pendingDraft;
    private bool _draftLoaded;
    private bool _applyingDraft;

    public NewThreadViewModel(ThreadServices services, IWorkspaceService workspace, ThreadSource source)
    {
        _services = services;
        _workspace = workspace;
        Source = source;
        Composer = new ComposerViewModel(ComposerForm.NewThread, services.Keyboard, services.Providers, StartAsync, services.OpenProviders);
        Composer.PropertyChanged += OnComposerChanged;
    }

    public ThreadSource Source { get; }

    public string Title { get; } = "New thread";

    public string EmptyStateText { get; } = "Send a message to start the thread.";

    public ComposerViewModel Composer { get; }

    /// <summary>The latest save of the draft: complete when nothing is on its way to the store.</summary>
    public Task DraftSave { get; private set; } = Task.CompletedTask;

    /// <summary>"Scratchpad", or a project's name: the header's pill and the chip under the composer.</summary>
    [ObservableProperty]
    public partial string LocationLabel { get; private set; } = string.Empty;

    /// <summary>"Runs now. One other thread is working."</summary>
    [ObservableProperty]
    public partial string RunsLine { get; private set; } = RunSentences.RunsLine(0);

    public void Activate() =>
        _subscription ??= Subscription.Start(token => _workspace.ObserveNewThreadAsync(Source, token), _services.Ui, Apply);

    public void Apply(NewThreadState state)
    {
        LocationLabel = state.Location.Label;
        RunsLine = RunSentences.RunsLine(state.OtherWorkingThreads);
        Composer.Apply(state.Composer);
        if (!_draftLoaded)
        {
            // The stored draft fills the form once; after that the form is what the user is typing.
            _draftLoaded = true;
            _applyingDraft = true;
            Composer.Text = state.DraftText;
            _applyingDraft = false;
        }
    }

    public void Dispose()
    {
        Composer.PropertyChanged -= OnComposerChanged;
        _subscription?.Dispose();
        FlushDraft();
        Composer.Detach();
    }

    private void OnComposerChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ComposerViewModel.Text) || _applyingDraft)
        {
            return;
        }

        lock (_draftGate)
        {
            _pendingDraft = Composer.Text;
            _draftTimer?.Dispose();
            _draftTimer = _services.Time.CreateTimer(_ => FlushDraft(), null, DraftDebounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Saves the pending draft now, if there is one. Runs on a timer thread or as the form is left.</summary>
    private void FlushDraft()
    {
        string? draft;
        lock (_draftGate)
        {
            draft = _pendingDraft;
            _pendingDraft = null;
            _draftTimer?.Dispose();
            _draftTimer = null;
        }

        if (draft is not null)
        {
            DraftSave = Task.Run(() => _workspace.SaveDraftAsync(Source, draft, CancellationToken.None));
        }
    }

    private void DropPendingDraft()
    {
        lock (_draftGate)
        {
            _pendingDraft = null;
            _draftTimer?.Dispose();
            _draftTimer = null;
        }
    }

    private async Task StartAsync(string text)
    {
        StartThreadResult result = await Task.Run(() => _services.Threads.StartAsync(Source, text, CancellationToken.None)).ConfigureAwait(false);
        if (result is ThreadStarted started)
        {
            // The thread now holds the text: the draft goes, and the new thread is what the window shows.
            DropPendingDraft();
            await _workspace.SaveDraftAsync(Source, string.Empty, CancellationToken.None).ConfigureAwait(false);
            await _workspace.SelectAsync(new ThreadSelected(started.Id), CancellationToken.None).ConfigureAwait(false);
            _services.Ui.Post(() =>
            {
                _applyingDraft = true;
                Composer.Text = string.Empty;
                _applyingDraft = false;
            });
        }
        else if (result is ThreadRefused refused)
        {
            // Nothing was created; the draft is kept and the composer says why.
            _services.Ui.Post(() => Composer.Block = refused.Reason);
        }
    }
}
