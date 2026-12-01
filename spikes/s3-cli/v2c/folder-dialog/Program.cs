// Feature 0004 V2c-11 (throwaway): Gtk.FileDialog.SelectFolderAsync through GirCore 0.8.1, as Gtk4FolderPicker would.
// usage: V2c11   (a person chooses ~/Documents, then runs it again and presses Cancel). GirCore 0.8.1 has no
// cancellable overload: the app cannot close the dialog itself.
Gtk.Module.Initialize();
var app = Gtk.Application.New("org.saffron.v2c11", Gio.ApplicationFlags.NonUnique);
app.OnActivate += async (_, _) =>
{
    var window = Gtk.ApplicationWindow.New(app); window.SetDefaultSize(200, 100); window.Present();
    var dialog = Gtk.FileDialog.New(); dialog.SetTitle("V2c-11: choose ~/Documents, or cancel");
    try
    {
        Gio.File? folder;
        folder = await dialog.SelectFolderAsync(window);
        string? path = folder?.GetPath();
        Console.WriteLine($"result: {(path is null ? "null" : path.StartsWith("/run/user/") ? "PORTAL PATH " + path : "path " + path)}");
    }
    catch (Exception e) { Console.WriteLine($"exception: {e.GetType().FullName}: {e.Message}"); }
    app.Quit();
};
return app.RunWithSynchronizationContext(null);
