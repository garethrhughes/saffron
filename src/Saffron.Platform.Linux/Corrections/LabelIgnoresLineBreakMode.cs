using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Backend gap 4: <c>LabelHandler</c> has no <c>LineBreakMode</c> mapping at all, so every label wraps and
/// none truncates. This maps it onto the native label's wrap and ellipsize settings. (<c>MaxLines</c> and
/// <c>TextTransform</c> are also unmapped and are not solved here: text is upper-cased before it is bound.)
/// Delete when the backend maps <c>LineBreakMode</c>.
/// </summary>
public static class LabelIgnoresLineBreakMode
{
    public static void Register() =>
        LabelHandler.Mapper.AppendToMapping(nameof(Label.LineBreakMode), (handler, label) =>
        {
            if (label is not Label mauiLabel || handler.PlatformView is not { } native)
            {
                return;
            }

            (bool wrap, Pango.EllipsizeMode ellipsize) = Translate(mauiLabel.LineBreakMode);
            native.SetWrap(wrap);
            native.SetWrapMode(WrapModeOf(mauiLabel.LineBreakMode));
            native.SetEllipsize(ellipsize);
        });

    /// <summary>GTK's label wraps at word boundaries and lets a longer word overflow; character wrap breaks such a word.</summary>
    public static Pango.WrapMode WrapModeOf(LineBreakMode mode) => mode == LineBreakMode.CharacterWrap ? Pango.WrapMode.WordChar : Pango.WrapMode.Word;

    public static (bool Wrap, Pango.EllipsizeMode Ellipsize) Translate(LineBreakMode mode) => mode switch
    {
        LineBreakMode.TailTruncation => (false, Pango.EllipsizeMode.End),
        LineBreakMode.HeadTruncation => (false, Pango.EllipsizeMode.Start),
        LineBreakMode.MiddleTruncation => (false, Pango.EllipsizeMode.Middle),
        LineBreakMode.NoWrap => (false, Pango.EllipsizeMode.None),
        _ => (true, Pango.EllipsizeMode.None),
    };
}
