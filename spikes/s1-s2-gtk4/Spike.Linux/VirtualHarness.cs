using System.Diagnostics;
using System.Text.Json;
using Spike.UI;

namespace Spike.Linux;

/// <summary>The same S2 measurements against the ScrollView-based fallback prototype.</summary>
public static class VirtualHarness
{
    public static async Task RunAsync(VirtualListPage page)
    {
        var result = new Dictionary<string, object?>();
        var scrolled = (Gtk.ScrolledWindow)page.Scroll.Handler!.PlatformView!;
        var adj = scrolled.GetVadjustment()!;
        var clock = scrolled.GetFrameClock()!;
        List<double>? frames = null, intervals = null;
        long start = 0, lastAfter = 0;
        clock.OnBeforePaint += (_, _) => start = Stopwatch.GetTimestamp();
        clock.OnAfterPaint += (_, _) =>
        {
            long now = Stopwatch.GetTimestamp();
            frames?.Add(Stopwatch.GetElapsedTime(start, now).TotalMilliseconds);
            if (lastAfter != 0)
                intervals?.Add(Stopwatch.GetElapsedTime(lastAfter, now).TotalMilliseconds);
            lastAfter = now;
        };
        async Task<object> Measure(int ms)
        {
            frames = [];
            intervals = [];
            await Task.Delay(ms);
            var f = frames;
            var n = intervals;
            frames = null;
            intervals = null;
            return new { frameMs = S2Harness.Stats(f), frameIntervalMs = S2Harness.Stats(n), over16_7 = f.Count(v => v > 16.7) };
        }
        object State()
        {
            using var process = Process.GetCurrentProcess();
            var (first, last) = page.VisibleRange();
            return new
            {
                mauiScrollY = Math.Round(page.Scroll.ScrollY, 1), gtkScrollValue = Math.Round(adj.GetValue(), 1), gtkUpper = Math.Round(adj.GetUpper(), 1),
                total = Math.Round(page.Total, 1), viewport = page.Scroll.Height,
                atBottom = Math.Abs(adj.GetValue() + adj.GetPageSize() - adj.GetUpper()) < 1.5,
                firstVisible = first, lastVisible = last, realized = page.RealizedCount, pool = page.PoolSize, inflationsTotal = S2Stats.Inflations,
                rssMb = Math.Round(process.WorkingSet64 / 1048576.0, 1), gcHeapMb = Math.Round(GC.GetTotalMemory(false) / 1048576.0, 1),
            };
        }
        object Measures(int lastIndex) => new
        {
            lastRow = S2Stats.MeasuresByRow.GetValueOrDefault(lastIndex),
            otherRows = S2Stats.MeasuresByRow.Where(p => p.Key != lastIndex).Sum(p => p.Value),
            otherRowCount = S2Stats.MeasuresByRow.Count(p => p.Key != lastIndex),
        };

        int seconds = Env.GetInt("SPIKE_S2_STREAM_S", 10);
        result["afterLoad"] = State();
        result["idle"] = await Measure(2000);

        page.JumpTo(page.Rows.Count - 1, end: true);
        await Task.Delay(600);
        page.JumpTo(page.Rows.Count - 1, end: true); // estimates above were replaced by measured heights: settle once more
        await Task.Delay(600);
        result["jumpToLast"] = State();

        page.StickToBottom = true;
        page.Relayout();
        await Task.Delay(300);
        S2Stats.MeasuresByRow.Clear();
        var last = page.Rows[^1];
        double before = page.HeightOf(last.Index);
        var handler = new List<double>();
        bool running = true;
        page.Dispatcher.StartTimer(TimeSpan.FromMilliseconds(1000.0 / 30), () =>
        {
            if (!running)
                return false;
            long t = Stopwatch.GetTimestamp();
            last.Text += " streamed tokens";
            page.Invalidate(last.Index);
            handler.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
            return true;
        });
        var streaming = await Measure(seconds * 1000);
        running = false;
        result["streamStick"] = new
        {
            updates = handler.Count, textLength = last.Text.Length, handlerMs = S2Harness.Stats(handler),
            handlerFirst50Ms = S2Harness.Stats(handler.Take(50).ToList()), handlerLast50Ms = S2Harness.Stats(handler.TakeLast(50).ToList()),
            frames = streaming, rowHeightBefore = before, rowHeightAfter = page.HeightOf(last.Index), measures = Measures(last.Index), state = State(),
        };
        File.WriteAllText(Path.Combine(Harness.OutDir, "s2-stream-remeasure"), "");
        await Task.Delay(900);
        page.StickToBottom = false;

        S2Stats.MeasuresByRow.Clear();
        page.JumpTo(5000);
        var jump = await Measure(1000);
        result["jumpTo5000"] = new { frames = jump, state = State(), topOf5000 = page.TopOf(5000) };

        page.JumpTo(page.Rows.Count - 1, end: true);
        await Task.Delay(600);
        int inflationsBefore = S2Stats.Inflations;
        uint tick = scrolled.AddTickCallback((_, _) =>
        {
            adj.SetValue(Math.Max(0, adj.GetValue() - 30));
            return true;
        });
        var scroll = await Measure(4000);
        scrolled.RemoveTickCallback(tick);
        result["scroll"] = new { frames = scroll, inflations = S2Stats.Inflations - inflationsBefore, state = State() };

        page.JumpTo(page.Rows.Count - 1, end: true);
        await Task.Delay(600);
        double valueBefore = adj.GetValue();
        var sw = Stopwatch.StartNew();
        page.Append(new Row(page.Rows.Count, "#appended " + S2Page.Fill(120, 3)));
        long appendMs = sw.ElapsedMilliseconds;
        var afterAppend = await Measure(1000);
        result["appendOneRow"] = new { handlerMs = appendMs, scrollValueBefore = valueBefore, frames = afterAppend, state = State() };

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        await Task.Delay(1000);
        result["finalAfterForcedGc"] = State();
        File.WriteAllText(Path.Combine(Harness.OutDir, "s2.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals }));
    }
}
