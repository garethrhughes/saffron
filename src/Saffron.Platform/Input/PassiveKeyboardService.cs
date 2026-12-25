using Saffron.Contracts.Input;
using Saffron.Core.Input;

namespace Saffron.Platform.Input;

/// <summary>
/// For a platform whose key hook is not built yet (Windows and Mac Catalyst, until their pass in slice 9):
/// shortcuts are written correctly on key caps, and nothing is ever delivered to a handler.
/// </summary>
public sealed class PassiveKeyboardService(KeyCapStyle style) : IKeyboardService
{
    public IDisposable Register(KeyChord chord, Func<bool> handler) => NoRegistration.Instance;

    public bool IsRepeat => false;

    public TimeSpan PressAge => TimeSpan.Zero;

    /// <summary>At once: these heads tell of no frames yet, and the wait begins as the view is made.</summary>
    public void AfterPaint(Action painted)
    {
        ArgumentNullException.ThrowIfNull(painted);
        painted();
    }

    public string Describe(KeyChord chord) => KeyCapText.Describe(chord, style);

    private sealed class NoRegistration : IDisposable
    {
        public static readonly NoRegistration Instance = new();

        public void Dispose()
        {
        }
    }
}
