using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>What a correction attaches to a text field doesn't keep the field (issue #86, code review). Needs no display.</summary>
public sealed class FieldOfHandlerTests
{
    [Fact]
    public void The_view_is_given_while_its_handler_is_there()
    {
        Entry entry = new();
        Handler handler = new() { VirtualView = entry };

        FieldOfHandler.Of(handler)().ShouldBeSameAs(entry);
        GC.KeepAlive(handler);
    }

    [Fact]
    public void The_handler_is_not_kept()
    {
        (Func<BindableObject?> field, WeakReference handler) = Made();
        GC.Collect();

        handler.IsAlive.ShouldBeFalse();
        field().ShouldBeNull();
    }

    // Not inlined, so that nothing of it is on the test's own stack.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Func<BindableObject?> Field, WeakReference Handler) Made()
    {
        Handler handler = new() { VirtualView = new Entry() };
        return (FieldOfHandler.Of(handler), new WeakReference(handler));
    }

    private sealed class Handler : IElementHandler
    {
        public object? PlatformView => null;

        public IElement? VirtualView { get; init; }

        public IMauiContext? MauiContext => null;

        public void SetMauiContext(IMauiContext mauiContext) => throw new NotSupportedException();

        public void SetVirtualView(IElement view) => throw new NotSupportedException();

        public void UpdateValue(string property) => throw new NotSupportedException();

        public void Invoke(string command, object? args) => throw new NotSupportedException();

        public void DisconnectHandler() => throw new NotSupportedException();
    }
}
