using Saffron.UI.Controls;

namespace Saffron.UI.Settings;

public sealed partial class ConnectionCommandFormView : ContentView
{
    public ConnectionCommandFormView() => InitializeComponent();

    /// <summary>The form has Add a value: not on a connection's page, where its values are listed with a button of their own.</summary>
    public bool AddsValues
    {
        get => AddValueButton.IsVisible;
        set => AddValueButton.IsVisible = value;
    }

    /// <summary>What <paramref name="focus"/> stands for here; null when it is none of this view's, or isn't there.</summary>
    internal VisualElement? TargetOf(ConnectionsFocus focus, object? item) => focus switch
    {
        ConnectionsFocus.FormOffer => RowOf(OfferRows, item)?.GetVisualTreeDescendants().OfType<Button>().FirstOrDefault(button => button.IsVisible),
        ConnectionsFocus.FormSplit => SplitButton.IsEnabled ? SplitButton : PutBackButton,
        ConnectionsFocus.FormValue => EmptyFieldOf(RowOf(FormValueRows, item)),
        ConnectionsFocus.FormAddValue => AddsValues ? AddValueButton : null,
        _ => null,
    };

    private static Element? RowOf(Layout rows, object? item) => rows.Children.OfType<Element>().FirstOrDefault(row => ReferenceEquals(row.BindingContext, item));

    private static Entry? EmptyFieldOf(Element? row)
    {
        Entry[] fields = [.. row?.GetVisualTreeDescendants().OfType<Entry>().Where(field => field.Parent is VisualElement { IsVisible: true }) ?? []];
        return fields.FirstOrDefault(field => string.IsNullOrEmpty(field.Text)) ?? fields.LastOrDefault();
    }
}
