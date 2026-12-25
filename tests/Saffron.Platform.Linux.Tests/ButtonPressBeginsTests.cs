using System.Runtime.InteropServices;
using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Tests.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Feature 0041, D-37: a stock button tells when a press of it begins, on a real GTK button (skipped without a display, <see cref="GtkLibrary"/>).</summary>
[Collection(nameof(GLibMainContext))]
public sealed class ButtonPressBeginsTests
{
    public ButtonPressBeginsTests() => Assert.SkipUnless(GtkLibrary.HasDisplay, "GTK has no display here.");

    [Fact]
    public void A_key_tells_at_its_first_activate_and_again_only_after_the_click()
    {
        Gtk.Button native = Gtk.Button.New();
        List<bool> began = [];
        ButtonPressBeginsUnseen.Watch(native, began.Add);

        Emit(native, "activate");
        Emit(native, "activate");
        began.ShouldBe([false]);

        Emit(native, "clicked");
        Emit(native, "activate");
        began.ShouldBe([false, false]);
    }

    // GirCore has no call for it. A button that was never shown sends no click of its own.
    private static void Emit(Gtk.Button native, string signal) =>
        Marshal.GetDelegateForFunctionPointer<EmitByName>(NativeLibrary.GetExport(NativeLibrary.Load("libgobject-2.0.so.0"), "g_signal_emit_by_name"))(native.Handle.DangerousGetHandle(), signal);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void EmitByName(nint instance, [MarshalAs(UnmanagedType.LPUTF8Str)] string signal);
}
