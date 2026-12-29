using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>What the window told of the user being there (feature 0049, AC-6), in order: a press as null, a thread that was on screen by its id.</summary>
public sealed class FakeUserPresence : IUserPresence
{
    public List<ThreadId?> Told { get; } = [];

    public void Acted() => Told.Add(null);

    public void Saw(ThreadId thread) => Told.Add(thread);
}
