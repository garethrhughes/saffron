using Saffron.UI.Controls;

namespace Saffron.UI.Settings;

public sealed partial class ConnectionAddressView : ContentView
{
    public ConnectionAddressView()
    {
        InitializeComponent();
        KeyboardFocus.SetLeft(AddressBox, () => (BindingContext as ConnectionAddressField)?.Left());
    }

    /// <summary>The field itself.</summary>
    internal VisualElement Box => AddressBox;
}
