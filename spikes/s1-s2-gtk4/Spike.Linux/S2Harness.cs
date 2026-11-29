using System.Diagnostics;
using System.Text.Json;
using Microsoft.Maui.Controls;
using Spike.UI;

namespace Spike.Linux;

/// <summary>
/// S2 measurements. Frame time = wall time on the GTK main thread from the frame clock's before-paint signal to its
/// after-paint signal (GTK runs update/tick callbacks, layout and paint between the two, all on the UI thread).
/// </summary>
public static class S2Harness
{
    static readonly Dictionary<string, object?> Result = [];
    static List<double>? _frames;
    static List<double>? _intervals;
    static long _frameStart, _lastAfter;

    public static async Task RunAsync(S2Page page)
    {
        var scrolled = (Gtk.ScrolledWindow)page.List.Handler!.PlatformView!;
        var adj = scrolled.GetVadjustment()!;
        var clock = scrolled.GetFrameClock()!;
        clock.OnBeforePaint += (_, _) => _frameStart = Stopwatch.GetTimestamp();
        clock.OnAfterPaint += (_, _) =>
        {
            long now = Stopwatch.GetTimestamp();
            _frames?.Add(Stopwatch.GetElapsedTime(_frameStart, now).TotalMilliseconds);
            if (_lastAfter != 0)
                _intervals?.Add(Stopwatch.GetElapsedTime(_lastAfter, now).TotalMilliseconds);
            _lastAfter = now;
        };

        int streamSeconds = Env.GetInt("SPIKE_S2_STREAM_S", 10);
        Result["renderer"] = scrolled.GetNative()?.GetSurface()?.GetType().Name + " / GSK_RENDERER=" + Env.Get("GSK_RENDERER", "(default)") + " / GDK_BACKEND=" + Env.Get("GDK_BACKEND", "(default)");
        Result["rows"] = page.Rows.Count;
        Result["afterLoad"] = Snapshot(page, adj);

        // 1. Idle frames (nothing changing).
        Result["idle"] = await MeasureAsync(2000, null);

        // 2. Jump to the last item.
        var last = page.Rows[^1];
        var sw = Stopwatch.StartNew();
        page.List.ScrollTo(page.Rows.Count - 1, position: ScrollToPosition.End, animate: false);
        await Task.Delay(1000);
        Result["jumpToLast"] = new { ms = sw.ElapsedMilliseconds, state = Snapshot(page, adj) };

        // 3. Stream into the last row 30 times a second, with no help: does the view stay at the bottom, does the row grow?
        S2Stats.Reset();
        double heightBefore = RowHeight(last);
        Result["streamNoAssist"] = await StreamAsync(page, last, 3);
        Result["streamNoAssistState"] = new { rowHeightBefore = heightBefore, rowHeightAfter = RowHeight(last), label = LabelState(last), state = Snapshot(page, adj), measures = Measures(last.Index) };
        await MarkAsync("s2-stream-noassist");

        // 4. Stream with a native stick-to-bottom: follow the adjustment's upper bound.
        bool stick = true;
        adj.OnChanged += (a, _) =>
        {
            if (stick)
                a.SetValue(a.GetUpper() - a.GetPageSize());
        };
        adj.SetValue(adj.GetUpper() - adj.GetPageSize());
        await Task.Delay(500);
        S2Stats.Reset();
        heightBefore = RowHeight(last);
        Result["streamStick"] = await StreamAsync(page, last, streamSeconds);
        Result["streamStickState"] = new { rowHeightBefore = heightBefore, rowHeightAfter = RowHeight(last), state = Snapshot(page, adj), measures = Measures(last.Index) };
        await MarkAsync("s2-stream-stick");

        // 4b. As 4, plus a native nudge after each update: re-measure the one streaming row and give GTK its new height.
        S2Stats.Reset();
        heightBefore = RowHeight(last);
        Result["streamStickRemeasure"] = await StreamAsync(page, last, streamSeconds, remeasure: true);
        Result["streamStickRemeasureState"] = new { rowHeightBefore = heightBefore, rowHeightAfter = RowHeight(last), label = LabelState(last), state = Snapshot(page, adj), measures = Measures(last.Index) };
        await MarkAsync("s2-stream-remeasure");
        stick = false;

        // 5. Jump to an item in the middle, then back to the end.
        S2Stats.Reset();
        sw.Restart();
        page.List.ScrollTo(5000, position: ScrollToPosition.Start, animate: false);
        var jump = await MeasureAsync(1000, null);
        Result["jumpTo5000"] = new { frames = jump, state = Snapshot(page, adj), inflations = S2Stats.Inflations };
        page.List.ScrollTo(page.Rows.Count - 1, position: ScrollToPosition.End, animate: false);
        await Task.Delay(800);
        Result["jumpBackToLast"] = Snapshot(page, adj);

        // 6. Scroll up steadily, 30 px per frame, for 4 seconds.
        S2Stats.Reset();
        uint tick = scrolled.AddTickCallback((_, _) =>
        {
            adj.SetValue(Math.Max(0, adj.GetValue() - 30));
            return true;
        });
        var scroll = await MeasureAsync(4000, null);
        scrolled.RemoveTickCallback(tick);
        Result["scroll"] = new { frames = scroll, inflations = S2Stats.Inflations, state = Snapshot(page, adj) };

        // 7. What a collection change costs (the handler reloads the whole model on any change).
        adj.SetValue(adj.GetUpper() - adj.GetPageSize());
        await Task.Delay(500);
        double before = adj.GetValue();
        sw.Restart();
        page.Rows.Add(new Row(page.Rows.Count, "#appended " + S2Page.Fill(120, 3)));
        long addMs = sw.ElapsedMilliseconds;
        var afterAdd = await MeasureAsync(1000, null);
        Result["appendOneRow"] = new { handlerMs = addMs, scrollValueBefore = before, state = Snapshot(page, adj), frames = afterAdd };

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        await Task.Delay(1500);
        Result["finalAfterForcedGc"] = Snapshot(page, adj);
        Result["idleCpuPercentOfOneCore"] = await IdleCpuAsync();
        File.WriteAllText(Path.Combine(Harness.OutDir, "s2.json"), JsonSerializer.Serialize(Result, new JsonSerializerOptions { WriteIndented = true }));
    }

    static async Task<object> StreamAsync(S2Page page, Row last, int seconds, bool remeasure = false)
    {
        var handler = new List<double>();
        int updates = 0;
        bool running = true;
        page.Dispatcher.StartTimer(TimeSpan.FromMilliseconds(1000.0 / 30), () =>
        {
            if (!running)
                return false;
            long t = Stopwatch.GetTimestamp();
            last.Text += " streamed tokens";
            if (remeasure)
                Remeasure(last);
            handler.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
            updates++;
            return true;
        });
        var frames = await MeasureAsync(seconds * 1000, null);
        running = false;
        return new
        {
            updates, updatesPerSecond = Math.Round(updates / (double)seconds, 1), textLength = last.Text.Length, handlerMs = Stats(handler),
            handlerFirst50Ms = Stats(handler.Take(50).ToList()), handlerLast50Ms = Stats(handler.TakeLast(50).ToList()), frames,
        };
    }

    static async Task<object> MeasureAsync(int ms, Action? _)
    {
        _frames = [];
        _intervals = [];
        await Task.Delay(ms);
        var frames = _frames;
        var intervals = _intervals;
        _frames = null;
        _intervals = null;
        return new { frameMs = Stats(frames), frameIntervalMs = Stats(intervals), over16_7 = frames.Count(f => f > 16.7) };
    }

    public static object Stats(List<double> values)
    {
        if (values.Count == 0)
            return new { count = 0 };
        var sorted = values.Order().ToArray();
        double P(double p) => Math.Round(sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(p * sorted.Length) - 1)], 2);
        return new { count = sorted.Length, p50 = P(0.50), p95 = P(0.95), p99 = P(0.99), max = Math.Round(sorted[^1], 2), mean = Math.Round(sorted.Average(), 2) };
    }

    static async Task<double> IdleCpuAsync()
    {
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var wall = Stopwatch.StartNew();
        await Task.Delay(3000);
        process.Refresh();
        return Math.Round((process.TotalProcessorTime - cpu).TotalMilliseconds / wall.ElapsedMilliseconds * 100, 1);
    }

    static async Task MarkAsync(string name)
    {
        File.WriteAllText(Path.Combine(Harness.OutDir, name), "");
        await Task.Delay(900);
    }

    static RowView? ViewFor(Row row)
    {
        foreach (var reference in S2Stats.Views)
            if (reference.TryGetTarget(out var view) && view.Row == row && view.Handler?.PlatformView is Gtk.Widget widget && widget.GetMapped())
                return view;
        return null;
    }

    /// <summary>What the stock handler only does when a row's width changes: measure the row and set its height request.</summary>
    static void Remeasure(Row row)
    {
        if (ViewFor(row) is not { } view || view.Handler?.PlatformView is not Gtk.Widget widget)
            return;
        int width = widget.GetAllocatedWidth();
        view.InvalidateMeasure();
        var size = ((Microsoft.Maui.IView)view).Measure(width, double.PositiveInfinity);
        int height = Math.Max((int)Math.Ceiling(size.Height), 20);
        ((Microsoft.Maui.IView)view).Arrange(new Microsoft.Maui.Graphics.Rect(0, 0, width, height));
        widget.SetSizeRequest(-1, height);
    }

    static object? LabelState(Row row)
    {
        if (ViewFor(row)?.TextLabel.Handler?.PlatformView is not Gtk.Label label)
            return null;
        label.GetLayout().GetSize(out _, out int h);
        return new { textLength = label.GetText().Length, layoutHeightPx = Math.Round(h / 1024.0, 1), lines = label.GetLayout().GetLineCount(), allocatedHeight = label.GetAllocatedHeight() };
    }

    static double RowHeight(Row row)
    {
        foreach (var reference in S2Stats.Views)
            if (reference.TryGetTarget(out var view) && view.Row == row && view.Handler?.PlatformView is Gtk.Widget widget && widget.GetMapped())
                return widget.GetAllocatedHeight();
        return -1;
    }

    static object Measures(int lastIndex) => new
    {
        lastRow = S2Stats.MeasuresByRow.GetValueOrDefault(lastIndex),
        otherRows = S2Stats.MeasuresByRow.Where(p => p.Key != lastIndex).Sum(p => p.Value),
        otherRowCount = S2Stats.MeasuresByRow.Count(p => p.Key != lastIndex),
        inflations = S2Stats.Inflations,
    };

    static object Snapshot(S2Page page, Gtk.Adjustment adj)
    {
        var mapped = new List<int>();
        int alive = 0;
        foreach (var reference in S2Stats.Views)
        {
            if (!reference.TryGetTarget(out var view))
                continue;
            alive++;
            if (view.Row is { } row && view.Handler?.PlatformView is Gtk.Widget widget && widget.GetMapped())
                mapped.Add(row.Index);
        }
        mapped.Sort();
        using var process = Process.GetCurrentProcess();
        return new
        {
            scrollValue = Math.Round(adj.GetValue(), 1),
            scrollUpper = Math.Round(adj.GetUpper(), 1),
            pageSize = Math.Round(adj.GetPageSize(), 1),
            atBottom = Math.Abs(adj.GetValue() + adj.GetPageSize() - adj.GetUpper()) < 1.5,
            mappedRows = mapped.Count,
            firstMapped = mapped.Count > 0 ? mapped[0] : -1,
            lastMapped = mapped.Count > 0 ? mapped[^1] : -1,
            rowViewsAlive = alive,
            inflationsTotal = S2Stats.Inflations,
            rssMb = Math.Round(process.WorkingSet64 / 1048576.0, 1),
            gcHeapMb = Math.Round(GC.GetTotalMemory(false) / 1048576.0, 1),
        };
    }
}
