namespace Saffron.UI.Settings;

public sealed partial class ConnectionWebFormView : ContentView
{
    public ConnectionWebFormView() => InitializeComponent();

    /// <summary>What <paramref name="focus"/> stands for here.</summary>
    internal VisualElement TargetOf(ConnectionsFocus focus, object? item)
    {
        if (focus == ConnectionsFocus.FormAddress)
        {
            return AddressView.Box;
        }

        Entry[] fields = [.. KeyRows.Children.OfType<Element>().FirstOrDefault(row => ReferenceEquals(row.BindingContext, item))?.GetVisualTreeDescendants().OfType<Entry>() ?? []];

        // The header first when it has none; else the key, where what is wrong is most often.
        return fields.Length == 0 ? AddKeyButton : (VisualElement?)fields.FirstOrDefault(field => string.IsNullOrEmpty(field.Text)) ?? fields[^1];
    }
}
