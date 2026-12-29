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
/// again and writes to <c>perf.json</c>: the time from asking for the list to the file's header with its count, and from
/// opening that file to its lines (applied, and painted), every post to the UI thread and the frame times meanwhile and
/// while the diff is then scrolled for the seconds given, the box of the one 5,000-character line, and the same for a
/// 2,000-row file list. With <c>changes-many-files</c> it opens forty files and scrolls once through them all, each read as
/// it comes near (feature 0050, AC-13). Nothing is asserted: the numbers go into the features' documents.
/// </summary>
public sealed partial class Gtk4Shell
{
    private const int ScrollStepMilliseconds = 8;
    private const double ScrollStepPixels = 240;
    private const int FileKeyPresses = 60;

    private static readonly TimeSpan LoadPatience = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ChangesSettle = TimeSpan.FromMilliseconds(400);

    private static bool MeasuresChanges(string? fixture) => fixture is Fixtures.Changes20000Lines or Fixtures.ManyFiles;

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

        // A closed panel has no files.
        bool hasMany = changes.Files.Count > 1;
        workspace.ChangesPanel.IsOpen = false;
        await Task.Delay(ChangesSettle);
        if (hasMany)
        {
            await MeasureManyFilesAsync(page, changes, () => workspace.ChangesPanel.IsOpen = true, frames, posts, json);
            json.WriteEndObject();
            clock.OnBeforePaint -= frames.OnBefore;
            clock.OnAfterPaint -= frames.OnAfter;
            return;
        }

        // 1. The 20,000-line file: closed, then the panel opened, where it stands folded with its count, then the file opened. The fake sends its eleven batches unpaced: the worst case.
        long linesAt = 0;
        void OnInserted(int index, int count) => linesAt = Stopwatch.GetTimestamp();

        changes.Lines.Inserted += OnInserted;
        frames.Clear();
        posts.Take();
        posts.Recording = true;
        long opened = Stopwatch.GetTimestamp();
        workspace.ChangesPanel.IsOpen = true;
        await UntilAsync(() => changes.IsLoaded && !changes.IsFileLoading);
        long countedAt = Stopwatch.GetTimestamp();
        await Task.Delay(ChangesSettle);
        json.WriteStartObject("openPanelWith20000Lines");
        json.WriteNumber("rows", changes.Lines.Count);
        json.WriteNumber("headerWithCountMs", Since(opened, countedAt));
        json.WriteNumber("headerWithCountPaintedMs", frames.FirstPaintAfter(countedAt, opened));
        WriteTimes(json, "post", posts.Take());
        WriteTimes(json, "frame", frames.Milliseconds());
        json.WriteEndObject();

        frames.Clear();
        opened = Stopwatch.GetTimestamp();
        linesAt = 0;
        DiffFileRow longFile = HeadersOf(changes).First();
        longFile.ToggleCommand.Execute(null);
        double pressed = Since(opened, Stopwatch.GetTimestamp());
        await UntilAsync(() => longFile.State == DiffFileState.Read);
        await Task.Delay(ChangesSettle);
        posts.Recording = false;
        changes.Lines.Inserted -= OnInserted;

        VirtualList? diff = FindList(page, ChangesSentences.DiffList);
        Gtk.ScrolledWindow? scrolled = diff?.Handler?.PlatformView as Gtk.ScrolledWindow;
        json.WriteStartObject("open20000Lines");
        json.WriteNumber("lines", changes.Lines.Count);
        json.WriteNumber("pressMs", pressed);
        json.WriteNumber("linesAppliedMs", Since(opened, linesAt));
        json.WriteNumber("linesPaintedMs", frames.FirstPaintAfter(linesAt, opened));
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

    /// <summary>Forty files: from asking for the list to the first lines, then once through all of them.</summary>
    private static async Task MeasureManyFilesAsync(Page page, ChangesViewModel changes, Action open, FrameTimes frames, TimedUiDispatcher posts, Utf8JsonWriter json)
    {
        long firstLinesAt = 0;
        void OnInserted(int index, int count) => firstLinesAt = firstLinesAt == 0 && HeadersOf(changes).Any(static file => file.State == DiffFileState.Read) ? Stopwatch.GetTimestamp() : firstLinesAt;

        changes.Lines.Inserted += OnInserted;
        frames.Clear();
        posts.Take();
        posts.Recording = true;
        long opened = Stopwatch.GetTimestamp();
        open();
        await UntilAsync(() => changes.IsLoaded && !changes.IsFileLoading);
        long nearAt = Stopwatch.GetTimestamp();
        await Task.Delay(ChangesSettle);
        changes.Lines.Inserted -= OnInserted;
        VirtualList? diff = FindList(page, ChangesSentences.DiffList);
        json.WriteStartObject("openManyFiles");
        json.WriteNumber("files", changes.Files.Count);
        json.WriteNumber("filesRead", HeadersOf(changes).Count(static file => file.State == DiffFileState.Read));
        json.WriteNumber("firstLinesAppliedMs", Since(opened, firstLinesAt));
        json.WriteNumber("firstLinesPaintedMs", frames.FirstPaintAfter(firstLinesAt, opened));
        json.WriteNumber("allNearReadMs", Since(opened, nearAt));
        WriteTimes(json, "post", posts.Take());
        WriteTimes(json, "frame", frames.Milliseconds());
        json.WriteEndObject();

        frames.Clear();
        int steps = 0;
        long started = Stopwatch.GetTimestamp();
        if ((diff?.Handler?.PlatformView as Gtk.ScrolledWindow)?.GetVadjustment() is { } vertical)
        {
            while (vertical.GetValue() < vertical.GetUpper() - vertical.GetPageSize() - 1 || changes.IsFileLoading)
            {
                changes.UserMoved();
                vertical.SetValue(Math.Min(vertical.GetValue() + ScrollStepPixels, vertical.GetUpper() - vertical.GetPageSize()));
                steps++;
                await Task.Delay(ScrollStepMilliseconds);
            }
        }

        json.WriteStartObject("scrollManyFiles");
        json.WriteNumber("tookMs", Since(started, Stopwatch.GetTimestamp()));
        json.WriteNumber("steps", steps);
        json.WriteNumber("rows", changes.Lines.Count);
        json.WriteNumber("filesRead", HeadersOf(changes).Count(static file => file.State == DiffFileState.Read));
        WriteTimes(json, "post", posts.Take());
        WriteTimes(json, "frame", frames.Milliseconds());
        json.WriteNumber("rowViewsCreated", diff?.PooledViews ?? -1);
        json.WriteEndObject();
        posts.Recording = false;
    }

    private static IEnumerable<DiffFileRow> HeadersOf(ChangesViewModel changes) => changes.Lines.Rows.OfType<DiffFileRow>();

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
