using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>What a description change does to a container's GTK label.</summary>
public enum LabelChange
{
    /// <summary>The container is not in the accessible tree: its label is left alone.</summary>
    None,

    /// <summary>The label is set to the description.</summary>
    Set,

    /// <summary>The description was cleared: the label is set to the empty string, so the old name is not announced.</summary>
    Clear,
}

/// <summary>
/// Gap 28 of spike S1/S2 (found by feature 0002, AC-24): every MAUI layout, content view and border on this backend
/// is a GTK widget of the <c>generic</c> role, and GTK 4 follows ARIA, which prohibits naming that role: a tool row
/// or the failure card reached a screen reader with no name whatever its <c>SemanticProperties.Description</c> said.
/// A content view or border the UI puts in the accessible tree (<c>AutomationProperties.IsInAccessibleTree</c>) is
/// given the <c>group</c> role when its handler connects, before GTK realises its accessible context (the role
/// cannot change after that), and its accessible label from the description, again whenever that changes; a
/// description that is cleared sets the label empty (a reset crashes the AT-SPI bridge: <see cref="AccessibleTextResetCrashes"/>). <c>IsInAccessibleTree</c> is read only when the handler connects
/// and when the description changes: setting it later does not change the role, so the UI sets it before the view
/// is shown. Delete when the backend gives a container a role that can be named.
/// </summary>
public static partial class GenericContainersHaveNoAccessibleName
{
    /// <summary>GTK_ACCESSIBLE_ROLE_GENERIC in gtkenums.h.</summary>
    public const int GenericRole = 15;

    /// <summary>GTK_ACCESSIBLE_ROLE_GROUP in gtkenums.h.</summary>
    public const int GroupRole = 18;

    private const string GtkLibrary = "libgtk-4.so.1";
    private const string GObjectLibrary = "libgobject-2.0.so.0";
    private const string RoleKey = "SaffronAccessibleRole";

    public static void Register()
    {
        string description = SemanticProperties.DescriptionProperty.PropertyName;
        ContentViewHandler.Mapper.AppendToMapping(RoleKey, (handler, view) => ApplyRole(handler.PlatformView, view));
        ContentViewHandler.Mapper.AppendToMapping(description, (handler, view) => ApplyName(handler.PlatformView, view));
        BorderHandler.Mapper.AppendToMapping(RoleKey, (handler, view) => ApplyRole(handler.PlatformView, view));
        BorderHandler.Mapper.AppendToMapping(description, (handler, view) => ApplyName(handler.PlatformView, view));
    }

    /// <summary>What to do to the label of a container when its description is <paramref name="description"/>.</summary>
    public static LabelChange LabelChangeFor(bool inAccessibleTree, string? description) =>
        !inAccessibleTree ? LabelChange.None : string.IsNullOrEmpty(description) ? LabelChange.Clear : LabelChange.Set;

    /// <summary>The role to give a widget whose role is <paramref name="currentRole"/>, or null to leave it.</summary>
    public static int? RoleFor(bool inAccessibleTree, int currentRole) => inAccessibleTree && currentRole == GenericRole ? GroupRole : null;

    /// <summary>The number GTK gives the role named <paramref name="nick"/> (for example <c>group</c>), read from GTK's own enum type.</summary>
    public static int NativeRole(string nick)
    {
        nint enumClass = g_type_class_ref(gtk_accessible_role_get_type());
        try
        {
            nint value = g_enum_get_value_by_nick(enumClass, nick);
            return value == 0 ? -1 : Marshal.ReadInt32(value);
        }
        finally
        {
            g_type_class_unref(enumClass);
        }
    }

    private static void ApplyRole(Gtk.Widget? native, object view)
    {
        if (native is null || view is not BindableObject bindable)
        {
            return;
        }

        nint handle = native.Handle.DangerousGetHandle();
        if (RoleFor(AutomationProperties.GetIsInAccessibleTree(bindable) == true, gtk_accessible_get_accessible_role(handle)) is int role)
        {
            SetRole(handle, role);
        }
    }

    private static void ApplyName(Gtk.Widget? native, object view)
    {
        if (native is null || view is not BindableObject bindable)
        {
            return;
        }

        string? name = SemanticProperties.GetDescription(bindable);
        switch (LabelChangeFor(AutomationProperties.GetIsInAccessibleTree(bindable) == true, name))
        {
            case LabelChange.Set:
                Gtk4Accessibility.SetLabel(native, name!);
                break;
            case LabelChange.Clear:
                // Not a reset, which crashes GTK 4.22's AT-SPI bridge (AccessibleTextResetCrashes); a group is never named from its content.
                Gtk4Accessibility.SetLabel(native, string.Empty);
                break;
            default:
                break;
        }
    }

    internal static void SetRole(nint widget, int role)
    {
        GValue value = default;
        g_value_init(ref value, gtk_accessible_role_get_type());
        try
        {
            g_value_set_enum(ref value, role);
            g_object_set_property(widget, "accessible-role", ref value);
        }
        finally
        {
            g_value_unset(ref value);
        }
    }

    [LibraryImport(GtkLibrary)]
    private static partial nuint gtk_accessible_role_get_type();

    [LibraryImport(GtkLibrary)]
    private static partial int gtk_accessible_get_accessible_role(nint self);

    [LibraryImport(GObjectLibrary)]
    private static partial nint g_type_class_ref(nuint type);

    [LibraryImport(GObjectLibrary)]
    private static partial void g_type_class_unref(nint typeClass);

    [LibraryImport(GObjectLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint g_enum_get_value_by_nick(nint enumClass, string nick);

    [LibraryImport(GObjectLibrary)]
    private static partial nint g_value_init(ref GValue value, nuint type);

    [LibraryImport(GObjectLibrary)]
    private static partial void g_value_set_enum(ref GValue value, int number);

    [LibraryImport(GObjectLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial void g_object_set_property(nint target, string name, ref GValue value);

    [LibraryImport(GObjectLibrary)]
    private static partial void g_value_unset(ref GValue value);

    /// <summary>GValue: a GType followed by two 64-bit data slots (gobject/gvalue.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct GValue
    {
        public nuint Type;
        public ulong Data0;
        public ulong Data1;
    }
}
