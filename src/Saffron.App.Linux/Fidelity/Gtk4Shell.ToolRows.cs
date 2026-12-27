using System.Globalization;
using System.Text.Json;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Fakes;
using Saffron.UI.Controls;
using Saffron.UI.Shell;
using Saffron.UI.Threads;

namespace Saffron.App.Linux;

/// <summary>
/// The tool-rows fixture (DELTA-2026-12-27-tool-rows, "To check"): each step is shown, its boxes are written to <c>NN-name.json</c>, and the script that
/// started the app takes its picture before the next. <c>steps.json</c> says how many rows each box of a step has.
/// </summary>
public sealed partial class Gtk4Shell
{
    // A step is applied in one turn, laid out in the next frame, and scrolled to in the one after.
    private const int FramesToSettle = 6;
    private const uint PictureWatchMilliseconds = 20;

    private static async Task ShowToolRowsAsync(Page page, Gtk.Window window, VirtualList list, FakeWorld world, string directory)
    {
        await PictureAsync(Path.Combine(directory, "begin"));
        world.Start();
        ThreadViewModel thread = ((ShellViewModel)page.BindingContext).Workspace!.OpenThread!;
        IReadOnlyList<ToolRowsStep> steps = Fixtures.ToolRowsSteps();
        string NameOf(int index) => string.Create(CultureInfo.InvariantCulture, $"{index:00}-{steps[index].Name}");
        WriteSteps(steps, NameOf, Path.Combine(directory, "steps.json"));
        for (int index = 0; index < steps.Count; index++)
        {
            ToolRowsStep step = steps[index];
            if (step.Deltas.Count > 0)
            {
                world.Threads.Publish(Fixtures.ScriptedThread, [.. step.Deltas]);
                await FramesAsync(window);
            }

            if (step.Press is { } seq)
            {
                thread.Rows.Rows.OfType<ToolCallRow>().Single(row => row.Seq == seq).ToggleCommand.Execute(null);
                await FramesAsync(window);
            }

            if (step.ScrollsAway)
            {
                list.HandleKey(ListKey.Home);
                await FramesAsync(window);
                list.HandleKey(ListKey.End);
                await FramesAsync(window);
            }

            _ = WriteGeometry(page, window, Path.Combine(directory, NameOf(index) + ".json"));
            await File.WriteAllTextAsync(Path.Combine(directory, NameOf(index) + ".shown"), string.Empty);
            await PictureAsync(Path.Combine(directory, NameOf(index) + ".taken"));
        }
    }

    private static void WriteSteps(IReadOnlyList<ToolRowsStep> steps, Func<int, string> nameOf, string path)
    {
        using FileStream stream = File.Create(path);
        using Utf8JsonWriter json = new(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartArray();
        for (int index = 0; index < steps.Count; index++)
        {
            json.WriteStartObject();
            json.WriteString("name", nameOf(index));
            json.WriteStartArray("rows");
            foreach (int rows in steps[index].Rows)
            {
                json.WriteNumberValue(rows);
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static Task FramesAsync(Gtk.Window window)
    {
        Gdk.FrameClock clock = window.GetFrameClock()!;
        TaskCompletionSource drawn = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int left = FramesToSettle;
        void OnAfterPaint(Gdk.FrameClock sender, EventArgs args)
        {
            if (--left > 0)
            {
                window.QueueDraw();
                return;
            }

            clock.OnAfterPaint -= OnAfterPaint;
            drawn.TrySetResult();
        }

        clock.OnAfterPaint += OnAfterPaint;
        window.QueueDraw();
        return drawn.Task;
    }

    private static Task PictureAsync(string taken)
    {
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        GLib.Functions.TimeoutAdd(GLib.Constants.PRIORITY_DEFAULT, PictureWatchMilliseconds, () =>
        {
            if (!File.Exists(taken))
            {
                return true;
            }

            done.TrySetResult();
            return false;
        });
        return done.Task;
    }
}
