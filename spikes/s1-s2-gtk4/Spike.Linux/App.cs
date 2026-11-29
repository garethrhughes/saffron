using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Spike.UI;

namespace Spike.Linux;

public class App : Application
{
    public App()
    {
        Palette.AddTo(Resources);
        TextStyles.AddTo(Resources);
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var page = Harness.CreatePage();
        var window = new Window(page)
        {
            Title = "Saffron spike",
            Width = Env.GetInt("SPIKE_W", 1440),
            Height = Env.GetInt("SPIKE_H", 900),
        };
        Harness.Attach(page);
        return window;
    }
}
