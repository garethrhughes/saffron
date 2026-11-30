using Microsoft.Maui.Dispatching;

namespace Saffron.UI.Infrastructure;

/// <summary>
/// The one way a view model reaches the UI thread: each batch of view-state changes is one post (feature
/// brief 0001, section 6.3 rule 3). Nothing else is run there.
/// </summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

/// <summary>Posts to the window's MAUI dispatcher.</summary>
public sealed class MauiUiDispatcher(IDispatcher dispatcher) : IUiDispatcher
{
    public void Post(Action action) => dispatcher.Dispatch(action);
}
