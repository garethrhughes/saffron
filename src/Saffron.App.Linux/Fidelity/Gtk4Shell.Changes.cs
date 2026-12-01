using System.Diagnostics;
using System.Text.Json;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Fakes;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Shell;

namespace Saffron.App.Linux;

/// <summary>
/// Check V2d-16 of feature 0005 (sections 8.4 and 13), compiled only with SAFFRON_FIDELITY_HOOKS. With
/// <c>--fidelity-fixture changes-20000-lines --fidelity-measure &lt;seconds&gt;</c> it closes the Changes panel, opens it
/// again and writes to <c>perf.json</c>: the time from asking for the list to the file's first lines (applied, and
/// painted) and to its last, every post to the UI thread while the eleven batches arrive, the frame times meanwhile and
/// while the list is then scrolled for the seconds given, the box of the one 5,000-character line, and the same for a
/// 2,000-row file list. Nothing is asserted: the numbers go into section 13.1.
/// </summary>
public sealed partial class Gtk4Shell
{
    private const int ScrollStepMilliseconds = 8;
    private const double ScrollStepPixels = 240;
    private const int FileKeyPresses = 60;

    private static readonly TimeSpan LoadPatience = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ChangesSettle = TimeSpan.FromMilliseconds(400);

    private static bool MeasuresChanges(string? fixture) => fixture == Fixtures.Changes20000Lines;

    private static VirtualList? FindList(Page page, string name) =>
        ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<VirtualList>()
            .FirstOrDefault(list => SemanticProperties.GetDescription(list) == name && list.IsVisible && list.Height > 0);

    private static async Task MeasureChangesAsync(Page page, ShellViewModel shell, TimeSpan scrollFor, string path)
    {
        if (shell.Workspace is not { OpenThread: { } thread } workspace || TimedUiDispatcher.Current is not { } posts
            || (page.Handler?.PlatformView as Gtk.Widget)?.GetFrameClock() is not { } clock)
        {
            return;
        }

        ChangesViewModel changes = thread.Changes;
        FrameTimes frames = new();
        clock.OnBeforePaint += frames.OnBefore;
        clock.OnAfterPaint += frames.OnAfter;
        using FileStream stream = File.Create(path);
        using Utf8JsonWriter json = new(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();

        // 1. The 20,000-line file: closed, then opened. The fake sends its eleven batches unpaced: the worst case.
        workspace.ChangesPanel.IsOpen = false;
        await Task.Delay(ChangesSettle);
        long firstLinesAt = 0;
        long lastLinesAt = 0;
        void OnInserted(int index, int count)
        {
            lastLinesAt = Stopwatch.GetTimestamp();
            firstLinesAt = firstLinesAt == 0 ? lastLinesAt : firstLinesAt;
        }

        changes.Lines.Inserted += OnInserted;
        frames.Clear();
        posts.Take();
        posts.Recording = true;
        long opened = Stopwatch.GetTimestamp();
        workspace.ChangesPanel.IsOpen = true;
        await UntilAsync(() => changes.IsLoaded && !changes.IsFileLoading);
        await Task.Delay(ChangesSettle);
        posts.Recording = false;
        changes.Lines.Inserted -= OnInserted;

        VirtualList? diff = FindList(page, ChangesSentences.DiffList);
        Gtk.ScrolledWindow? scrolled = diff?.Handler?.PlatformView as Gtk.ScrolledWindow;
        json.WriteStartObject("open20000Lines");
        json.WriteNumber("lines", changes.Lines.Count);
        json.WriteNumber("firstLinesAppliedMs", Since(opened, firstLinesAt));
        json.WriteNumber("firstLinesPaintedMs", frames.FirstPaintAfter(firstLinesAt, opened));
        json.WriteNumber("lastLinesAppliedMs", Since(opened, lastLinesAt));
        json.WriteNumber("lastLinesPaintedMs", frames.FirstPaintAfter(lastLinesAt, opened));
        WriteTimes(json, "post", posts.Take());
        WriteTimes(json, "frame", frames.Milliseconds());
        json.WriteNumber("rowViewsCreated", diff?.PooledViews ?? -1);
        json.WriteNumber("rowViewsRealised", diff?.RealisedCount ?? -1);
        json.WriteNumber("scrollExtent", Math.Round(scrolled?.GetVadjustment()?.GetUpper() ?? -1, 1));
        json.WriteEndObject();

        // 2. The one 5,000-character line: its row's box and its label's, and whether the list grew sideways.
        json.WriteStartObject("longLine");
        View? row = diff is null ? null : ((IVisualTreeElement)diff).GetVisualTreeDescendants().OfType<ContentView>()
            .FirstOrDefault(view => view.BindingContext is DiffLineRow { Text.Length: >= Fixtures.LongLineCharacters });
        json.WriteNumber("characters", (row?.BindingContext as DiffLineRow)?.Text.Length ?? -1);
        WriteBox(json, "row", row, scrolled);
        WriteBox(json, "label", row is null ? null : ((IVisualTreeElement)row).GetVisualTreeDescendants().OfType<Label>().FirstOrDefault(), scrolled);
        json.WriteNumber("listWidth", Math.Round(diff?.Width ?? -1, BoxDecimals));
        json.WriteNumber("horizontalExtent", Math.Round(scrolled?.GetHadjustment()?.GetUpper() ?? -1, 1));
        json.WriteNumber("horizontalPage", Math.Round(scrolled?.GetHadjustment()?.GetPageSize() ?? -1, 1));
        json.WriteEndObject();

        // 3. Scrolling the 20,000 rows: steps down and up the whole list, then the End and Home keys.
        frames.Clear();
        int steps = 0;
        if (diff is not null && scrolled?.GetVadjustment() is { } vertical)
        {
            long until = Stopwatch.GetTimestamp() + (long)(scrollFor.TotalSeconds * Stopwatch.Frequency);
            double direction = 1;
            while (Stopwatch.GetTimestamp() < until)
            {
                double limit = vertical.GetUpper() - vertical.GetPageSize();
                double next = vertical.GetValue() + (direction * ScrollStepPixels);
                direction = next >= limit ? -1 : next <= 0 ? 1 : direction;
                vertical.SetValue(Math.Clamp(next, 0, limit));
                steps++;
                await Task.Delay(ScrollStepMilliseconds);
            }

            diff.HandleKey(ListKey.End);
            await Task.Delay(ChangesSettle);
            diff.HandleKey(ListKey.Home);
            await Task.Delay(ChangesSettle);
        }

        json.WriteStartObject("scroll20000Lines");
        json.WriteNumber("seconds", scrollFor.TotalSeconds);
        json.WriteNumber("steps", steps);
        json.WriteNumber("stepPixels", ScrollStepPixels);
        WriteTimes(json, "frame", frames.Milliseconds());
        json.WriteNumber("rowViewsCreated", diff?.PooledViews ?? -1);
        json.WriteEndObject();

        // 4. The 2,000-row file list: Whole thread, then the Down key held and End.
        long filesAt = 0;
        void OnFilesReset() => filesAt = changes.Files.Count >= Fixtures.MostFilesListed ? Stopwatch.GetTimestamp() : filesAt;
        changes.Files.WasReset += OnFilesReset;
        frames.Clear();
        posts.Take();
        posts.Recording = true;
        opened = Stopwatch.GetTimestamp();
        changes.SelectScope(ChangesScope.WholeThread);
        await UntilAsync(() => changes.Files.Count >= Fixtures.MostFilesListed && !changes.IsFileLoading);
        await Task.Delay(ChangesSettle);
        posts.Recording = false;
        changes.Files.WasReset -= OnFilesReset;
        VirtualList? files = FindList(page, ChangesSentences.FileList);
        json.WriteStartObject("list2000Files");
        json.WriteNumber("files", changes.Files.Count);
        json.WriteNumber("listAppliedMs", Since(opened, filesAt));
        json.WriteNumber("listPaintedMs", frames.FirstPaintAfter(filesAt, opened));
        WriteTimes(json, "post", posts.Take());
        WriteTimes(json, "frame", frames.Milliseconds());
        frames.Clear();
        for (int press = 0; press < FileKeyPresses; press++)
        {
            changes.MoveSelection(FileMove.Down);
            await Task.Delay(ScrollStepMilliseconds);
        }

        changes.MoveSelection(FileMove.End);
        await Task.Delay(ChangesSettle);
        WriteTimes(json, "keysFrame", frames.Milliseconds());
        json.WriteNumber("rowViewsCreated", files?.PooledViews ?? -1);
        json.WriteNumber("listHeight", Math.Round(files?.Height ?? -1, BoxDecimals));
        json.WriteEndObject();

        json.WriteEndObject();
        clock.OnBeforePaint -= frames.OnBefore;
        clock.OnAfterPaint -= frames.OnAfter;
    }

    private static double Since(long from, long at) => at == 0 ? -1 : Math.Round(Stopwatch.GetElapsedTime(from, at).TotalMilliseconds, BoxDecimals);

    private static void WriteTimes(Utf8JsonWriter json, string name, double[] milliseconds)
    {
        double[] sorted = [.. milliseconds.Order()];
        double Percentile(double p) => sorted.Length == 0 ? 0 : sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(p * sorted.Length) - 1)];
        json.WriteNumber($"{name}s", sorted.Length);
        json.WriteNumber($"{name}MsP50", Math.Round(Percentile(0.5), BoxDecimals));
        json.WriteNumber($"{name}MsP95", Math.Round(Percentile(0.95), BoxDecimals));
        json.WriteNumber($"{name}MsMax", Math.Round(sorted.Length == 0 ? 0 : sorted[^1], BoxDecimals));
        json.WriteNumber($"{name}sOver16Ms", sorted.Count(time => time > FrameBudgetMilliseconds));
        json.WriteNumber($"{name}sOver33Ms", sorted.Count(time => time > 2 * FrameBudgetMilliseconds));
    }

    private static void WriteBox(Utf8JsonWriter json, string name, View? view, Gtk.Widget? within)
    {
        if (view?.Handler?.PlatformView is not Gtk.Widget widget || within is null || !widget.ComputeBounds(within, out Graphene.Rect box))
        {
            json.WriteNull(name);
            return;
        }

        json.WriteStartObject(name);
        json.WriteNumber("x", Math.Round(box.GetX(), BoxDecimals));
        json.WriteNumber("y", Math.Round(box.GetY(), BoxDecimals));
        json.WriteNumber("w", Math.Round(box.GetWidth(), BoxDecimals));
        json.WriteNumber("h", Math.Round(box.GetHeight(), BoxDecimals));
        json.WriteEndObject();
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        long until = Stopwatch.GetTimestamp() + (long)(LoadPatience.TotalSeconds * Stopwatch.Frequency);
        while (!condition() && Stopwatch.GetTimestamp() < until)
        {
            await Task.Delay(1);
        }
    }

    /// <summary>Each frame from the GTK frame clock's before-paint to its after-paint, as spike S2 measured it, and when it ended.</summary>
    private sealed class FrameTimes
    {
        private readonly List<(long EndedAt, double Milliseconds)> _frames = [];
        private long _started;

        public void OnBefore(Gdk.FrameClock sender, EventArgs args) => _started = Stopwatch.GetTimestamp();

        public void OnAfter(Gdk.FrameClock sender, EventArgs args)
        {
            if (_started != 0)
            {
                _frames.Add((Stopwatch.GetTimestamp(), Stopwatch.GetElapsedTime(_started).TotalMilliseconds));
            }
        }

        public void Clear() => _frames.Clear();

        public double[] Milliseconds() => [.. _frames.Select(frame => frame.Milliseconds)];

        /// <summary>When the first frame that ended after <paramref name="at"/> ended, in milliseconds since <paramref name="from"/>; -1 when none did.</summary>
        public double FirstPaintAfter(long at, long from)
        {
            foreach ((long endedAt, _) in _frames)
            {
                if (at != 0 && endedAt >= at)
                {
                    return Since(from, endedAt);
                }
            }

            return -1;
        }
    }
}
