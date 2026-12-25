using Saffron.Platform.Linux.Input;
using Saffron.Platform.Linux.Tests.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Infosec M-1 over the links, by the frame clock of a real window (skipped without a display, <see cref="GtkLibrary"/>).</summary>
[Collection(nameof(GLibMainContext))]
public sealed class PaintedFramesWindowTests
{
    public PaintedFramesWindowTests() => Assert.SkipUnless(GtkLibrary.HasDisplay, "GTK has no display here.");

    [Fact]
    public void What_is_asked_while_the_window_is_not_there_is_told_once_it_is_painted()
    {
        Gtk.Window window = Gtk.Window.New();
        PaintedFrames frames = new();
        frames.Follow(window);
        int told = 0;

        frames.After(() => told++);
        told.ShouldBe(0);
        window.Present();
        Until(() => told == 1);

        // Nothing moves in it: the frame is asked for.
        frames.After(() => told++);
        told.ShouldBe(1);
        Until(() => told == 2);

        window.SetVisible(false);
        frames.After(() => told++);
        GLib.MainContext context = GLib.MainContext.Default();
        while (context.Pending())
        {
            context.Iteration(false);
        }

        told.ShouldBe(2);
        window.Present();
        Until(() => told == 3);
        window.Destroy();
    }

    private static void Until(Func<bool> isDone)
    {
        bool isLate = false;
        uint limit = GLib.Functions.TimeoutAdd(GLib.Constants.PRIORITY_DEFAULT, 10_000, () => !(isLate = true));
        while (!isDone())
        {
            isLate.ShouldBeFalse();
            GLib.MainContext.Default().Iteration(true);
        }

        if (!isLate)
        {
            GLib.Functions.SourceRemove(limit);
        }
    }
}
