namespace Saffron.UI.Controls;

/// <summary>
/// Turns an element once every 800 ms while <c>Spinning.IsOn</c> is true, as the composer's and the Changes panel's
/// spinners do (DQ-54, DQ-67); first used by the Git row's Checking (DQ-105). A spinner is an icon
/// <see cref="Microsoft.Maui.Controls.Shapes.Path"/>, which is sealed, so this is attached rather than a subclass.
/// </summary>
public static class Spinning
{
    private const uint TurnMilliseconds = 800;
    private const string SpinName = "spin";
    private const double FullTurn = 360;

    public static readonly BindableProperty IsOnProperty = BindableProperty.CreateAttached(
        "IsOn", typeof(bool), typeof(Spinning), false, propertyChanged: (bindable, _, on) => Spin((VisualElement)bindable, (bool)on));

    public static bool GetIsOn(BindableObject view) => (bool)view.GetValue(IsOnProperty);

    public static void SetIsOn(BindableObject view, bool value) => view.SetValue(IsOnProperty, value);

    private static void Spin(VisualElement element, bool on)
    {
        element.HandlerChanged -= OnHandlerChanged;
        element.HandlerChanged += OnHandlerChanged;
        if (element.Handler is null)
        {
            // Nothing can move it before it is on a window, and MAUI throws rather than wait: it starts as it gets there.
            return;
        }

        element.AbortAnimation(SpinName);
        element.Rotation = 0;
        if (on)
        {
            new Animation(turn => element.Rotation = turn, 0, FullTurn)
                .Commit(element, SpinName, length: TurnMilliseconds, repeat: () => true);
        }
    }

    private static void OnHandlerChanged(object? sender, EventArgs e)
    {
        VisualElement element = (VisualElement)sender!;
        if (GetIsOn(element))
        {
            Spin(element, on: true);
        }
    }
}
