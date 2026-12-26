using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Spike.Terminal;

public static class Env
{
    public static string Get(string name, string fallback) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;
}

public class Program : GtkMauiApplication
{
    protected override MauiApp CreateMauiApp() => MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<App>()
        .ConfigureFonts(f => { f.AddFont("GeistMono-Regular.ttf", "GeistMono400"); f.AddFont("GeistMono-SemiBold.ttf", "GeistMono600"); })
        .ConfigureMauiHandlers(h => { h.AddHandler<DirectView, DirectViewHandler>(); h.AddHandler<VteView, VteViewHandler>(); })
        .Build();

    public static void Main(string[] args) => new Program().Run(args);
}

/// <summary>
/// One terminal in a window. SPIKE_VIEW = direct | canvas | vte. SPIKE_CHILD = the program, its arguments separated by "|".
/// The checks drive it with lines on the FIFO $SPIKE_OUT/ctl and read one JSON line back from $SPIKE_OUT/reply.
/// </summary>
public class App : Application
{
    static readonly string Out = Env.Get("SPIKE_OUT", ".");
    readonly Dictionary<string, double> _marks = [];
    readonly List<double> _frames = [], _intervals = [], _latency = [];
    readonly List<string> _escaped = [], _claimed = [];
    readonly MemoryStream _input = new();
    ITerm _term = null!;
    PosixPty? _pty;
    View _view = null!;
    Gtk.Widget _widget = null!;
    volatile bool _measuring;
    long _frameStart, _lastFrame;
    string? _clip;

    protected override Window CreateWindow(IActivationState? state)
    {
        string kind = Env.Get("SPIKE_VIEW", "direct");
        if (kind == "vte")
        {
            var term = new VteTerm();
            (_term, _view) = (term, new VteView { Term = term });
        }
        else
        {
            var term = new EngineTerm();
            term.Escaped += what => { lock (_escaped) _escaped.Add(what); };
            (_term, _view) = (term, kind == "canvas" ? new GraphicsView { Drawable = new CanvasDrawable(term) } : new DirectView { Term = term });
        }
        string[] size = Env.Get("SPIKE_SIZE", "").Split('x');
        if (size.Length == 2)
            (_view.WidthRequest, _view.HeightRequest) = (double.Parse(size[0], CultureInfo.InvariantCulture), double.Parse(size[1], CultureInfo.InvariantCulture));
        _view.HorizontalOptions = size.Length == 2 ? LayoutOptions.Start : LayoutOptions.Fill;
        _view.VerticalOptions = size.Length == 2 ? LayoutOptions.Start : LayoutOptions.Fill;
        _view.HandlerChanged += (_, _) => { if (_view.Handler?.PlatformView is Gtk.Widget w) { _widget = w; Start(w); } };
        var page = new ContentPage { Padding = 0, BackgroundColor = Color.FromArgb("#282c34"), Content = new Grid { Children = { _view } } };
        return new Window(page) { Width = 1440, Height = 900, Title = "Saffron terminal spike" };
    }

    void Start(Gtk.Widget widget)
    {
        if (_term is EngineTerm engine && _view is GraphicsView)
        {
            EngineKeys.Attach(widget, engine);
            widget.AddTickCallback((w, _) => { if (engine.IsDirty) w.QueueDraw(); return true; });
        }
        int ticks = 0;
        widget.AddTickCallback((w, clock) =>
        {
            if (++ticks == 1)
            {
                clock.OnBeforePaint += (_, _) => _frameStart = Stopwatch.GetTimestamp();
                clock.OnAfterPaint += (_, _) => AfterPaint();
            }
            if (ticks < 5) return true;
            Shortcuts(w);
            w.GrabFocus();
            Run();
            return false;
        });
    }

    /// <summary>Saffron's own shortcuts: seen on the window before the terminal, in the capture phase, and kept.</summary>
    void Shortcuts(Gtk.Widget w)
    {
        var keys = Gtk.EventControllerKey.New();
        keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        keys.OnKeyPressed += (_, e) =>
        {
            bool ctrl = e.State.HasFlag(Gdk.ModifierType.ControlMask), shift = e.State.HasFlag(Gdk.ModifierType.ShiftMask), alt = e.State.HasFlag(Gdk.ModifierType.AltMask);
            uint lower = Gdk.Functions.KeyvalToLower(e.Keyval);
            if (!ctrl || alt || !((shift && lower is >= 'a' and <= 'z') || (!shift && lower == '`'))) return false;
            _claimed.Add((shift ? "Ctrl+Shift+" : "Ctrl+") + (char)lower);
            return true;
        };
        ((Gtk.Widget)w.GetRoot()!).AddController(keys);
    }

    void AfterPaint()
    {
        long now = Stopwatch.GetTimestamp();
        if (_measuring)
        {
            _frames.Add(Stopwatch.GetElapsedTime(_frameStart, now).TotalMilliseconds);
            if (_lastFrame != 0) _intervals.Add(Stopwatch.GetElapsedTime(_lastFrame, now).TotalMilliseconds);
        }
        _lastFrame = now;
    }

    void Run()
    {
        string home = Path.Combine(Out, "home");
        Directory.CreateDirectory(home);
        var env = new Dictionary<string, string>
        {
            ["HOME"] = home, ["USER"] = "spike", ["LOGNAME"] = "spike", ["SHELL"] = "/bin/bash", ["PATH"] = "/usr/local/bin:/usr/bin:/bin",
            ["TERM"] = "xterm-256color", ["COLORTERM"] = "truecolor", ["LANG"] = "C.UTF-8", ["OUT"] = Out,
        };
        string[] child = Env.Get("SPIKE_CHILD", "/bin/bash|--norc|-i").Split('|');
        (int cols, int rows) = _term.Size;
        _pty = PosixPty.Spawn(child[0], child, env, home, Math.Max(cols, 2), Math.Max(rows, 1));
        _term.Input += bytes =>
        {
            lock (_input) _input.Write(bytes);
            // VTE writes to its terminal itself; the engine's bytes are ours to write.
            if (_term is EngineTerm) _pty.Write(bytes);
        };
        _term.SizeChanged += (c, r) => _pty.Resize(c, r);
        _term.Attach(_pty);
        new Thread(Control) { IsBackground = true }.Start();
        File.WriteAllText(Path.Combine(Out, "ready"), "");
    }

    void Control()
    {
        using var commands = new StreamReader(new FileStream(Path.Combine(Out, "ctl"), FileMode.Open, FileAccess.ReadWrite));
        while (commands.ReadLine() is { } line)
        {
            string[] parts = line.Split(' ', 2);
            string argument = parts.Length > 1 ? parts[1] : "";
            object? answer;
            if (parts[0] == "bench") answer = Bench(argument);
            else
            {
                var done = new TaskCompletionSource<object?>();
                Dispatcher.Dispatch(() => { try { done.SetResult(Command(parts[0], argument)); } catch (Exception e) { done.SetResult(new { error = e.ToString() }); } });
                answer = done.Task.Result;
            }
            string temp = Path.Combine(Out, "reply.tmp");
            File.WriteAllText(temp, JsonSerializer.Serialize(answer));
            File.Move(temp, Path.Combine(Out, "reply"), true);
        }
    }

    object? Command(string name, string argument)
    {
        switch (name)
        {
            case "feed": _term.Feed(Convert.FromBase64String(argument)); return true;
            case "send": _pty!.Write(Convert.FromBase64String(argument)); return true;
            case "paste": _term.Paste(Encoding.UTF8.GetString(Convert.FromBase64String(argument))); return true;
            case "size":
                double[] wh = [.. argument.Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture))];
                _view.HorizontalOptions = _view.VerticalOptions = LayoutOptions.Start;
                // One to three pixels over: the backend truncates sizes, and VTE keeps a pixel of padding of its own.
                (_view.WidthRequest, _view.HeightRequest) = (wh[0] * _term.Cell.W + 3, wh[1] * _term.Cell.H + 3);
                return true;
            case "input": // what was sent to the program since the last ask
                lock (_input) { byte[] all = _input.ToArray(); _input.SetLength(0); return Convert.ToHexString(all); }
            case "claimed": { string[] c = [.. _claimed]; _claimed.Clear(); return c; }
            case "escaped": lock (_escaped) { string[] c = [.. _escaped]; _escaped.Clear(); return c; }
            case "clipread":
                string? was = _clip; _clip = null;
                _ = Gdk.Display.GetDefault()!.GetClipboard().ReadTextAsync().ContinueWith(t => _clip = t.IsCompletedSuccessfully ? t.Result : "(none)");
                return was;
            case "prompt": // is the shell itself in the foreground, and is it reading a line?
                return new { shellInForeground = PosixPty.ForegroundGroup(_pty!.Master) == _pty.Pid, bracketed = (_term as EngineTerm)?.Terminal.BracketedPasteMode };
            case "clipboard": Gdk.Display.GetDefault()!.GetClipboard().SetText(argument); return true;
            default:
                (int x, int y) = _term.CursorCell;
                (int cols, int rows) = _term.Size;
                return new { screen = _term.Screen(), x, y, cols, rows, cell = new[] { _term.Cell.W, _term.Cell.H }, lines = _term.Lines, selection = _term.Selection(),
                    title = (_term as EngineTerm)?.Terminal.Title, widget = new[] { _widget.GetWidth(), _widget.GetHeight() }, child = _pty!.Pid, rss = Environment.WorkingSet / 1048576 };
        }
    }

    /// <summary>"command to type" then ";" then the ms after which Ctrl+C is pressed (0: let it finish). READY> is the prompt.</summary>
    object Bench(string argument)
    {
        int split = argument.LastIndexOf(';');
        string command = argument[..split];
        int interruptMs = int.Parse(argument[(split + 1)..], CultureInfo.InvariantCulture);
        _frames.Clear(); _intervals.Clear(); _latency.Clear(); _lastFrame = 0;
        (_term as EngineTerm)?.DrawMs.Clear();
        using var stop = new CancellationTokenSource();
        // Is the UI thread free? A callback is posted every 10 ms at normal priority, as an input event would come; how late does it run?
        var probe = new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                long posted = Stopwatch.GetTimestamp();
                GLib.Functions.IdleAdd(0, () => { if (_measuring) _latency.Add(Stopwatch.GetElapsedTime(posted).TotalMilliseconds); return false; });
                Thread.Sleep(10);
            }
        });
        TimeSpan cpu = Process.GetCurrentProcess().TotalProcessorTime;
        var clock = Stopwatch.StartNew();
        _measuring = true;
        probe.Start();
        _pty!.Write(Encoding.UTF8.GetBytes(command + "\r"));
        double interruptAt = 0;
        if (interruptMs > 0)
        {
            Thread.Sleep(interruptMs);
            interruptAt = clock.Elapsed.TotalMilliseconds;
            _pty.Write("\x03"u8);
        }
        // Done when the last line with text is the prompt again, checked on the UI thread, where the user would see it.
        while (clock.Elapsed.TotalSeconds < 60)
        {
            var seen = new TaskCompletionSource<bool>();
            Dispatcher.Dispatch(() => seen.SetResult(clock.ElapsedMilliseconds > 100 && _term.Screen().LastOrDefault(l => l.Trim().Length > 0)?.TrimEnd().EndsWith("READY>") == true));
            if (seen.Task.Result) break;
            Thread.Sleep(5);
        }
        double end = clock.Elapsed.TotalMilliseconds;
        _measuring = false;
        stop.Cancel();
        probe.Join();
        return new
        {
            ms = Math.Round(end), interruptToPromptMs = interruptMs > 0 ? Math.Round(end - interruptAt, 1) : (double?)null,
            cpuMs = Math.Round((Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds),
            frames = Stats(_frames), draw = Stats((_term as EngineTerm)?.DrawMs ?? []), frameIntervals = Stats(_intervals), uiLatency = Stats(_latency), size = $"{_term.Size}", rssMiB = Environment.WorkingSet / 1048576,
        };
    }

    static object Stats(List<double> values)
    {
        double[] v = [.. values.Order()];
        double At(double p) => v.Length == 0 ? 0 : Math.Round(v[Math.Min(v.Length - 1, (int)(p * v.Length))], 2);
        return new { n = v.Length, p50 = At(.5), p95 = At(.95), p99 = At(.99), max = At(1), over16 = v.Count(x => x > 16.7) };
    }
}
