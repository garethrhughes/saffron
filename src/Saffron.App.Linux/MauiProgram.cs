using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Saffron.Contracts.Input;
using Saffron.Contracts.Windowing;
using Saffron.Core.Diagnostics;
using Saffron.Platform;
using Saffron.Platform.Linux;
using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Input;
using Saffron.Platform.Linux.Windowing;
using Saffron.Platform.Logging;
using Saffron.Platform.Startup;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Shell;

namespace Saffron.App.Linux;

/// <summary>
/// The Linux composition root. Types are registered explicitly: no assembly scanning (proposal 0001,
/// section 6). This and <see cref="Program"/> are the only code that knows every project.
/// </summary>
public static class MauiProgram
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
            .UseSaffronGtk4Corrections(Fonts.All.ToDictionary(face => face.Alias, face => new PangoFont(face.Family, face.Weight)))
            .ConfigureMauiHandlers(handlers =>
            {
                handlers.AddHandler<SelectableLabel, SelectableLabelHandler>();
                handlers.AddHandler<ContentButton>(_ => new ContentButtonHandler<ContentButton>(ContentButtons));
            });

        AppPaths paths = AppPaths.ForThisMachine();
        builder.Logging.AddSaffronFileLogging(new LoggingOptions(), paths);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<IAppPaths>(paths);
        builder.Services.AddSingleton<Gtk4WindowChrome>();
        builder.Services.AddSingleton<IWindowChrome>(services => services.GetRequiredService<Gtk4WindowChrome>());
        builder.Services.AddSingleton<Gtk4KeyboardService>();
        builder.Services.AddSingleton<IKeyboardService>(services => services.GetRequiredService<Gtk4KeyboardService>());
        builder.Services.AddSingleton<ShellViewModel>();
        builder.Services.AddSingleton<ShellPage>();
        builder.Services.AddSingleton<Gtk4Shell>();

        return builder.Build();
    }

    /// <summary>How the native button handler talks to the UI's button type, which Saffron.Platform.Linux never sees.</summary>
    private static ContentButtonAdapter<ContentButton> ContentButtons { get; } = new(
        Activate: button => button.Activate(),
        CssClass: button => PlaceholderButtonStates.ShapeOf(button.Variant).Name,
        MappedProperties: [nameof(ContentButton.Variant)]);
}
