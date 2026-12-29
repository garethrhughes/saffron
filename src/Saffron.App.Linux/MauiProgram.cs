using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Saffron.App.Linux.Composition;
using Saffron.Contracts.Input;
using Saffron.Contracts.Windowing;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.Platform;
using Saffron.Platform.Linux;
using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Input;
using Saffron.Platform.Linux.Links;
using Saffron.Platform.Linux.Terminal;
using Saffron.Platform.Linux.Windowing;
using Saffron.Platform.Logging;
using Saffron.Platform.Startup;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Settings;
using Saffron.UI.Shell;
using Saffron.UI.Terminal;
using Saffron.UI.Threads;

namespace Saffron.App.Linux;

/// <summary>
/// The Linux composition root. Types are registered explicitly: no assembly scanning (proposal 0001,
/// section 6). This and <see cref="Program"/> are the only code that knows every project.
/// The engine is the default composition (<see cref="EngineServices.AddSaffronEngine"/>); a build with the
/// fidelity hooks composes the in-memory fakes instead when <c>--fidelity-fixture</c> names a fixture.
/// </summary>
public static partial class MauiProgram
{
    public static MauiApp CreateMauiApp(LaunchOptions options)
    {
        MauiAppBuilder builder = MauiApp.CreateBuilder();
        builder
            .UseMauiAppLinuxGtk4<SaffronApp>()
            .ConfigureFonts(fonts =>
            {
                foreach (FontFace face in Fonts.All)
                {
                    fonts.AddFont(face.FileName, face.Alias);
                }
            })
            .UseSaffronGtk4Corrections(Fonts.All.ToDictionary(face => face.Alias, face => new PangoFont(face.Family, face.Weight)), ControlAdapters)
            .ConfigureMauiHandlers(handlers =>
            {
                handlers.AddHandler<SelectableLabel, SelectableLabelHandler>();
                handlers.AddHandler<ContentButton>(_ => new ContentButtonHandler<ContentButton>(ContentButtons));
                handlers.AddHandler<ShellTerminal>(_ => new TerminalHandler<ShellTerminal>(ShellTerminalClient.Adapter));
            });

        AppPaths paths = DataPaths(options);
        builder.Logging.AddSaffronFileLogging(new LoggingOptions(), paths);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<IAppPaths>(paths);
        builder.Services.AddSingleton<Gtk4WindowChrome>();
        builder.Services.AddSingleton<IWindowChrome>(services => services.GetRequiredService<Gtk4WindowChrome>());
        builder.Services.AddSingleton<Gtk4KeyboardService>();
        builder.Services.AddSingleton<IKeyboardService>(services => services.GetRequiredService<Gtk4KeyboardService>());
        builder.Services.AddSingleton<Gtk4FolderPicker>();
        builder.Services.AddSingleton<IFolderPicker>(services => services.GetRequiredService<Gtk4FolderPicker>());
        builder.Services.AddSingleton<IClipboardWriter, Gtk4Clipboard>();
        builder.Services.AddSingleton<IPrimarySelection, Gtk4PrimarySelection>();
        builder.Services.AddSingleton(services => new Gtk4FileOpener(services.GetService<IFileIdentityReader>() ?? new StatxFileIdentityReader(), services.GetRequiredService<ILogger<Gtk4FileOpener>>()));
        builder.Services.AddSingleton<IFileOpener>(services => services.GetRequiredService<Gtk4FileOpener>());
        builder.Services.AddSingleton<Gtk4ReplyLinkOpener>();
        builder.Services.AddSingleton<IReplyLinkOpener>(services => services.GetRequiredService<Gtk4ReplyLinkOpener>());
        builder.Services.AddSingleton<ShellViewModel>();
        builder.Services.AddSingleton<ShellPage>();
        builder.Services.AddSingleton<Gtk4Shell>();
        builder.Services.AddSingleton<AppLifetime>();

        bool usesFixture = false;
        AddFixture(builder.Services, options, paths, ref usesFixture);
        if (!usesFixture)
        {
            builder.Services.AddSaffronEngine(paths);
        }

        return builder.Build();
    }

    /// <summary>The folder beside the real data folder that every fixture's data and logs go to.</summary>
    public const string FixtureDataFolder = "saffron-fixtures";

    /// <summary>
    /// Where this launch keeps its data. A fixture never opens the real data folder: its scripted threads,
    /// made-up session handles and settings would be found there by the real engine on the next launch.
    /// </summary>
    public static AppPaths DataPaths(LaunchOptions options) => options.FidelityFixture is null
        ? AppPaths.ForThisMachine()
        : AppPaths.Under(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), FixtureDataFolder),
            linuxNaming: true);

    /// <summary>True when this build can show <paramref name="name"/>. A build without the fidelity hooks has no fixture.</summary>
    public static bool IsKnownFixture(string name)
    {
        bool known = false;
        CheckFixture(name, ref known);
        return known;
    }

    /// <summary>Composes the fakes for the fixture the command line names, in a build that has them.</summary>
    static partial void AddFixture(IServiceCollection services, LaunchOptions options, IAppPaths paths, ref bool added);

    static partial void CheckFixture(string name, ref bool known);

    /// <summary>How the native button handler talks to the UI's button type, which Saffron.Platform.Linux never sees.</summary>
    private static ContentButtonAdapter<ContentButton> ContentButtons { get; } = new(
        Activate: button => button.Activate(),
        CssClass: button => ButtonStates.ShapeOf(button.Variant).Name,
        MappedProperties: [nameof(ContentButton.Variant)],
        PointerChanged: static (button, hovered, pressed) =>
            button.PointerState = pressed ? ButtonPointerState.Pressed : hovered ? ButtonPointerState.Hover : ButtonPointerState.Rest,
        FocusChanged: static (button, focused) => button.SetKeyboardFocus(focused, KeyboardStop.IsMovedByUser?.Invoke() != false),
        FocusVisibleChanged: static (button, visible) => button.KeyboardFocusVisible = visible,
        KeyShortcuts: Tooltip.GetKeyShortcuts,
        KeyShortcutsProperty: Tooltip.KeyShortcutsProperty.PropertyName,
        KeyboardActivate: button => button.ActivateFromKeyboard(),
        IsLink: static button => button.IsLink,
        KeyboardPressBegan: static button => button.BeginKeyboardPress(),
        PointerPressBegan: static button => button.BeginPointerPress());

    /// <summary>What the corrections for stock controls ask the UI: a control's variant, the composer's keys and its height.</summary>
    private static Gtk4ControlAdapters ControlAdapters { get; } = new(
        CssClassOf: ControlClasses.GetClass,
        CssClassProperty: ControlClasses.ClassProperty.PropertyName,
        EditorKey: ComposerView.HandleKey,
        EditorNaturalHeight: static (editor, natural) => ConnectionFields.ApplyNaturalHeight(editor, natural) ?? ComposerView.ApplyNaturalHeight(editor, natural),
        EditorGutter: GutterOf,
        EditorFrontMatter: FrontMatterOf,
        FinishesShortScrolls: VirtualList.FinishesShortScrolls,
        TextFieldLeft: KeyboardFocus.HasLeft,
        IsRead: KeyboardStop.GetIsRead,
        ReadFocusChanged: static (part, focused) => KeyboardStop.SetFocused((View)part, focused),
        PressBegan: PressStart.GetBegan,
        PressBeganProperty: PressStart.BeganProperty.PropertyName,
        WheelMoves: WheelOver.GetList);

    /// <summary>The colours the UI declares for an editor's front matter (AgentsMarkdown), in the platform's terms; null when not coloured.</summary>
    // Not coloured until both colours are known, so a missing one never draws text invisible (infosec L-3, 2026-12-07).
    private static Gtk4FrontMatterColours? FrontMatterOf(Microsoft.Maui.Controls.BindableObject editor) =>
        EditorFrontMatter.GetColours(editor)
            && EditorFrontMatter.GetFenceColor(editor) is { } fence && EditorFrontMatter.GetKeyColor(editor) is { } key
            ? new Gtk4FrontMatterColours(Colour(fence, 1), Colour(key, 1))
            : null;

    /// <summary>The line gutter the UI declares on an editor (DQ-88), in the platform's terms; null when it has none.</summary>
    private static Gtk4EditorGutter? GutterOf(Microsoft.Maui.Controls.BindableObject editor)
    {
        if (!EditorGutter.GetShows(editor))
        {
            return null;
        }

        return new Gtk4EditorGutter(
            [.. EditorGutter.GetChanged(editor)],
            EditorGutter.GetMarked(editor),
            Number: Colour(EditorGutter.GetNumberColor(editor), Metrics.Agents.GutterNumberOpacity),
            Bar: Colour(EditorGutter.GetBarColor(editor), 1),
            MarkedBar: Colour(EditorGutter.GetMarkedColor(editor), 1),
            MarkedTint: Colour(EditorGutter.GetMarkedColor(editor), Metrics.Agents.GutterTintOpacity),
            Width: Metrics.Agents.GutterWidth,
            BarLeft: Metrics.Agents.GutterLeft,
            BarWidth: Metrics.Agents.GutterBarWidth,
            NumberEnd: Metrics.Agents.GutterNumberEnd);
    }

    private static Gtk4Colour Colour(Microsoft.Maui.Graphics.Color? colour, double opacity) =>
        colour is null ? default : new Gtk4Colour(colour.Red, colour.Green, colour.Blue, colour.Alpha * opacity);
}
