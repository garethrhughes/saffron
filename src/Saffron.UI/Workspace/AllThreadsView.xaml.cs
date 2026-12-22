using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Workspace;

public sealed partial class AllThreadsView : ContentView
{
    private readonly AllThreadsFocus _focus;
    private AllThreadsViewModel? _all;

    public AllThreadsView()
    {
        InitializeComponent();
        SetUp(Threads);
        _focus = new AllThreadsFocus(Threads);
    }

    /// <summary>
    /// The list as All threads uses it: read from its top, every line's height known, and the paging keys while it is shown.
    /// Before it has its rows, which arrive with the binding context: it lays them out as it is set when they do.
    /// </summary>
    internal static void SetUp(VirtualList list)
    {
        list.FollowsTail = false;
        list.TakesPagingKeys = true;
        list.RowTemplate = AllThreadsRowTemplate.Instance;
        list.RowHeight = static line => ((AllThreadsEntry)line).Height;
        list.RowEstimate = Metrics.AllThreads.RowHeight;
        list.TopInset = Metrics.AllThreads.ListPaddingVertical;
        list.BottomInset = Metrics.AllThreads.ListPaddingVertical;
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_all is not null)
        {
            _all.Announced -= OnAnnounced;
            _all.Moving -= OnMoving;
            _all.Moved -= OnMoved;
        }

        _all = BindingContext as AllThreadsViewModel;
        if (_all is not null)
        {
            _all.Announced += OnAnnounced;
            _all.Moving += OnMoving;
            _all.Moved += OnMoved;
        }
    }

    private void OnMoving() => _focus.BeforeMove(_all!.Rows);

    private void OnMoved() => _focus.AfterMove(_all!.Rows);

    private static void OnAnnounced(string text) => ScreenReader.Announce(text);
}
