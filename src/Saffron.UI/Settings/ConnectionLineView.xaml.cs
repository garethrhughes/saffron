namespace Saffron.UI.Settings;

public sealed partial class ConnectionLineView : ContentView
{
    public ConnectionLineView() => InitializeComponent();

    /// <summary>What <paramref name="focus"/> stands for here; null when it is none of this view's, or isn't there.</summary>
    internal VisualElement? TargetOf(ConnectionsFocus focus, object? item) => focus switch
    {
        ConnectionsFocus.FormOffer => ConnectionCommandFormView.RowOf(OfferRows, item) as VisualElement,
        ConnectionsFocus.FormSplit => SplitButton.IsEnabled ? SplitButton : PutBackButton,
        _ => null,
    };
}
