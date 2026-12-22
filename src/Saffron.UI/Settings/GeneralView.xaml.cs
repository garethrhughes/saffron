using Microsoft.Maui.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

public sealed partial class GeneralView : ContentView
{
    public GeneralView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => FitContent();
    }

    // The frame's column is 760 wide and starts at the left, as the Providers page's; a narrower window gets what there is.
    private void FitContent()
    {
        if (Width <= 0)
        {
            return;
        }

        double gutters = 2 * Metrics.Providers.ContentPadding;
        double column = Math.Min(Metrics.Providers.ContentMaxWidth, Width - gutters);
        Title.WidthRequest = column;
        Sections.WidthRequest = column + gutters;
    }
}
