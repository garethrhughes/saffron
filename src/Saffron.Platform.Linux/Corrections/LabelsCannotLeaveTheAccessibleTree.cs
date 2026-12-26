using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// The backend doesn't read <c>AutomationProperties.IsInAccessibleTree</c>, so a label the UI takes out of the tree, because what holds it is named in its place,
/// is still read out by its text (found by feature 0044: a line a command printed as "Saffron: exited with code 0" is named "Output: …", and the label
/// under it said the words alone). Such a label is given the <c>presentation</c> role as its handler connects, before GTK realises its accessible context (the
/// role cannot change after that): GTK doesn't present a widget of that role. It is read once: the UI sets it before the label is shown. Delete when the
/// backend maps the property.
/// </summary>
public static class LabelsCannotLeaveTheAccessibleTree
{
    /// <summary>GTK_ACCESSIBLE_ROLE_PRESENTATION in gtkenums.h.</summary>
    public const int PresentationRole = 43;

    private const string RoleKey = "SaffronHiddenLabel";

    public static void Register() => LabelHandler.Mapper.AppendToMapping(RoleKey, static (handler, label) =>
    {
        if (handler.PlatformView is { } native && label is BindableObject bindable && Leaves(AutomationProperties.GetIsInAccessibleTree(bindable)))
        {
            GenericContainersHaveNoAccessibleName.SetRole(native.Handle.DangerousGetHandle(), PresentationRole);
        }
    });

    /// <summary>Only when the UI says so: a label nobody said anything of stays in the tree.</summary>
    public static bool Leaves(bool? inAccessibleTree) => inAccessibleTree == false;
}
