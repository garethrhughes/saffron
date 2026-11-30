using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Spike.UI;

namespace Spike.Linux;

/// <summary>Debug-only hooks: start-up timing, the element box dump, and the per-page measurements.</summary>
public static class Harness
{
    public static readonly string OutDir = Env.Get("SPIKE_OUT", Path.Combine(AppContext.BaseDirectory, "out"));
    static readonly string PageName = Env.Get("SPIKE_PAGE", "shell");
    static readonly List<string> Events = [];
    static readonly List<Dictionary<string, object>> Frames = [];

    public static double SinceMainMs => Stopwatch.GetElapsedTime(Program.MainTimestamp).TotalMilliseconds;

    public static void Log(string message)
    {
        var line = string.Create(CultureInfo.InvariantCulture, $"{SinceMainMs:F1} {message}");
        lock (Events)
        {
            Events.Add(line);
            File.AppendAllText(Path.Combine(OutDir, "events.log"), line + "\n");
        }
    }

    public static Page CreatePage()
    {
        Directory.CreateDirectory(OutDir);
        File.WriteAllText(Path.Combine(OutDir, "events.log"), "");
        Log($"create page {PageName} theme={SpikeOptions.Theme} corrected={SpikeOptions.Corrected}");
        return PageName switch
        {
            "shell" => new ShellPage(),
            "probes" => new ProbesPage(),
            "s2" => new S2Page(),
            "s6" => new S6Page(),
            "s2-virtual" => new VirtualListPage(),
            _ => throw new ArgumentException(PageName),
        };
    }

    public static void Attach(Page page)
    {
        page.HandlerChanged += (_, _) =>
        {
            if (page.Handler?.PlatformView is not Gtk.Widget widget)
                return;
            Log("page handler connected");
            if (page is S6Page && Env.Get("SPIKE_S6_CSS", "1") == "1")
                S6Chrome.LoadStylesheet();
            int tick = 0;
            Gdk.FrameClock? clock = null;
            widget.AddTickCallback((w, c) =>
            {
                tick++;
                if (clock == null)
                {
                    clock = c;
                    int painted = 0;
                    c.OnAfterPaint += (_, _) =>
                    {
                        if (painted++ < 12)
                        {
                            var frame = new Dictionary<string, object>
                            {
                                ["frame"] = painted,
                                ["sinceMainMs"] = Math.Round(SinceMainMs, 1),
                                ["sinceProcessStartMs"] = Math.Round((DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds, 0),
                                ["pageAllocated"] = $"{w.GetAllocatedWidth()}x{w.GetAllocatedHeight()}",
                                ["contentArranged"] = page is ContentPage { Content: { } content } ? $"{content.Width:F0}x{content.Height:F0}" : "",
                            };
                            Frames.Add(frame);
                        }
                    };
                }
                return tick < 3;
            });
            _ = RunAsync(page);
        };
    }

    static async Task RunAsync(Page page)
    {
        try
        {
            await Task.Delay(Env.GetInt("SPIKE_SETTLE_MS", 1500));
            File.WriteAllText(Path.Combine(OutDir, "startup.json"), JsonSerializer.Serialize(Frames, new JsonSerializerOptions { WriteIndented = true }));
            GeometryDump.Write(page, Path.Combine(OutDir, "geometry.json"));
            if (page is ShellPage)
                Decorations.Attach(page);
            if (page is S6Page s6)
                S6Harness.Attach(s6);
            if (page is ProbesPage probes)
                ProbeHooks.Attach(probes);
            Log("dump written");
            File.WriteAllText(Path.Combine(OutDir, "ready"), "");
            if (page is S2Page s2)
            {
                await S2Harness.RunAsync(s2);
                Log("s2 done");
            }
            if (page is VirtualListPage virtualList)
            {
                await VirtualHarness.RunAsync(virtualList);
                Log("s2-virtual done");
            }
            int quit = Env.GetInt("SPIKE_QUIT_MS", 0);
            if (quit > 0)
            {
                await Task.Delay(quit);
                Environment.Exit(0);
            }
        }
        catch (Exception ex)
        {
            Log("HARNESS ERROR " + ex);
            File.WriteAllText(Path.Combine(OutDir, "ready"), "error");
        }
    }
}
