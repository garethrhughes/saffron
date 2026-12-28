using Microsoft.Maui.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

public sealed partial class ProvidersView : ContentView
{
    public ProvidersView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => FitContent();
    }

    private void OnChooseAnswers(object? sender, EventArgs args)
    {
        VisualElement button = (VisualElement)sender!;
        AnswersMenu.Anchor = button;
        AnswersMenu.BindingContext = button.BindingContext;
        if (button.BindingContext is ProviderCardViewModel card)
        {
            card.AnswersMenuEscaped = () => button.Focus();
        }
    }

    // The frame's column is 760 wide and starts at the left; a narrower window gets what there is.
    private void FitContent()
    {
        if (Width <= 0)
        {
            return;
        }

        double gutters = 2 * Metrics.Providers.ContentPadding;
        double column = Math.Min(Metrics.Providers.ContentMaxWidth, Width - gutters);
        Title.WidthRequest = column;
        Cards.WidthRequest = column + gutters;
    }
}
