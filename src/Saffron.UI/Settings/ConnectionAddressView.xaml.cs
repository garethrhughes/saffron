using Saffron.UI.Controls;

namespace Saffron.UI.Settings;

public sealed partial class ConnectionAddressView : ContentView
{
    public ConnectionAddressView()
    {
        InitializeComponent();
        KeyboardFocus.SetLeft(AddressBox, () => (BindingContext as ConnectionAddressField)?.Left());
    }

    /// <summary>Tells the field of the presses of the button that uses its address: whether one counts is settled as it begins.</summary>
    internal static void TellPresses(Button button, Func<ConnectionAddressField?> field)
    {
        PressStart.SetBegan(button, isPointer => field()?.PressBegan(isPointer));
        button.Clicked += (_, _) => field()?.PressEnded();
    }

    /// <summary>The field itself.</summary>
    internal VisualElement Box => AddressBox;
}
