// Spike S5. Throwaway code: two ways to reach the Secret Service from .NET.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace S5;

/// <summary>Key is "saffron/&lt;kind&gt;/&lt;id&gt;" in the plan; here it is the two parts.</summary>
public interface ISecretStore
{
    Task<string?> GetAsync(string kind, string id, CancellationToken ct);
    Task SetAsync(string kind, string id, string secret, CancellationToken ct);
    Task<bool> DeleteAsync(string kind, string id, CancellationToken ct);
}

public enum SecretFailure { Unavailable, LockedOrDismissed, Other }

public sealed class SecretStoreException(SecretFailure failure, string detail) : Exception($"{failure}: {detail}")
{
    public SecretFailure Failure { get; } = failure;
}

internal static class Names
{
    // Hard-coded so that this spike can never address the owner's real item (service=saffron).
    public const string Service = "saffron-spike";
    public const string Schema = "org.freedesktop.Secret.Generic"; // what secret-tool writes, so both routes see the same items
}

/// <summary>P/Invoke to libsecret-1.so.0 (and glib for the attribute table). No child process.</summary>
public sealed unsafe partial class LibsecretStore : ISecretStore
{
    private const string Secret = "libsecret-1.so.0";
    private const string GLib = "libglib-2.0.so.0";
    private const int DontMatchName = 1 << 1; // SECRET_SCHEMA_DONT_MATCH_NAME

    [StructLayout(LayoutKind.Sequential)]
    private struct GError { public uint Domain; public int Code; public byte* Message; }

    [LibraryImport(GLib)] private static partial nint g_hash_table_new(nint hash, nint equal);
    [LibraryImport(GLib)] private static partial int g_hash_table_insert(nint table, nint key, nint value);
    [LibraryImport(GLib)] private static partial void g_hash_table_unref(nint table);
    [LibraryImport(GLib)] private static partial void g_error_free(GError* error);
    [LibraryImport(GLib)] private static partial byte* g_quark_to_string(uint quark);
    [LibraryImport(Secret)] private static partial nint secret_schema_newv(nint name, int flags, nint attributeTypes);
    [LibraryImport(Secret)] private static partial void secret_schema_unref(nint schema);
    [LibraryImport(Secret)] private static partial int secret_password_storev_sync(nint schema, nint attributes, nint collection, nint label, nint password, nint cancellable, GError** error);
    [LibraryImport(Secret)] private static partial nint secret_password_lookupv_sync(nint schema, nint attributes, nint cancellable, GError** error);
    [LibraryImport(Secret)] private static partial int secret_password_clearv_sync(nint schema, nint attributes, nint cancellable, GError** error);
    [LibraryImport(Secret)] private static partial void secret_password_free(nint password);

    public Task<string?> GetAsync(string kind, string id, CancellationToken ct) => Task.Run(() => With(kind, id, (schema, attributes, _) =>
    {
        GError* error = null;
        nint found = secret_password_lookupv_sync(schema, attributes, 0, &error);
        Throw(error);
        if (found == 0) return (string?)null;
        try { return Marshal.PtrToStringUTF8(found); }
        finally { secret_password_free(found); } // libsecret wipes the buffer
    }), ct);

    public Task SetAsync(string kind, string id, string secret, CancellationToken ct) => Task.Run(() => With(kind, id, (schema, attributes, pin) =>
    {
        GError* error = null;
        byte[] bytes = Encoding.UTF8.GetBytes(secret + "\0");
        try
        {
            fixed (byte* value = bytes)
                secret_password_storev_sync(schema, attributes, 0, pin($"Saffron spike {kind}/{id}"), (nint)value, 0, &error);
        }
        finally { Array.Clear(bytes); }
        Throw(error);
        return true;
    }), ct);

    public Task<bool> DeleteAsync(string kind, string id, CancellationToken ct) => Task.Run(() => With(kind, id, (schema, attributes, _) =>
    {
        GError* error = null;
        int removed = secret_password_clearv_sync(schema, attributes, 0, &error);
        Throw(error);
        return removed != 0;
    }), ct);

    private static T With<T>(string kind, string id, Func<nint, nint, Func<string, nint>, T> body)
    {
        var owned = new List<nint>();
        nint Pin(string text) { nint p = Marshal.StringToCoTaskMemUTF8(text); owned.Add(p); return p; }
        nint glib = NativeLibrary.Load(GLib);
        nint hash = NativeLibrary.GetExport(glib, "g_str_hash"), equal = NativeLibrary.GetExport(glib, "g_str_equal");
        nint types = g_hash_table_new(hash, equal), attributes = g_hash_table_new(hash, equal);
        nint schema = 0;
        try
        {
            foreach ((string name, string value) in new[] { ("service", Names.Service), ("kind", kind), ("id", id) })
            {
                g_hash_table_insert(types, Pin(name), 0); // SECRET_SCHEMA_ATTRIBUTE_STRING
                g_hash_table_insert(attributes, Pin(name), Pin(value));
            }
            schema = secret_schema_newv(Pin(Names.Schema), DontMatchName, types);
            return body(schema, attributes, Pin);
        }
        catch (DllNotFoundException ex) { throw new SecretStoreException(SecretFailure.Unavailable, ex.Message); }
        finally
        {
            if (schema != 0) secret_schema_unref(schema);
            g_hash_table_unref(attributes);
            g_hash_table_unref(types);
            foreach (nint p in owned) Marshal.FreeCoTaskMem(p);
        }
    }

    private static void Throw(GError* error)
    {
        if (error is null) return;
        string domain = Marshal.PtrToStringUTF8((nint)g_quark_to_string(error->Domain)) ?? "?";
        string message = Marshal.PtrToStringUTF8((nint)error->Message) ?? "";
        int code = error->Code;
        g_error_free(error);
        // Seen in the spike: no bus or no provider gives g-io-error / g-dbus-error; a locked collection
        // whose prompt cannot be shown or is dismissed gives secret-error 2 (SECRET_ERROR_IS_LOCKED) or g-io-error cancelled.
        SecretFailure failure = domain switch
        {
            "secret-error" when code == 2 => SecretFailure.LockedOrDismissed,
            "g-io-error-quark" when code == 19 => SecretFailure.LockedOrDismissed, // G_IO_ERROR_CANCELLED
            "g-io-error-quark" or "g-dbus-error-quark" or "g-spawn-error-quark" or "g-spawn-exit-error-quark" => SecretFailure.Unavailable,
            _ => SecretFailure.Other,
        };
        throw new SecretStoreException(failure, $"{domain} {code}: {message}");
    }
}

/// <summary>The process route: secret-tool, with the value on standard input and never in argv.</summary>
public sealed class SecretToolStore : ISecretStore
{
    public async Task<string?> GetAsync(string kind, string id, CancellationToken ct)
    {
        (int code, string output, string error) = await RunAsync(["lookup", .. Attributes(kind, id)], null, ct);
        if (code == 0) return output;
        if (error.Length == 0) return null; // secret-tool: exit 1 and silence means "no such item"
        throw Classify(error);
    }

    public async Task SetAsync(string kind, string id, string secret, CancellationToken ct)
    {
        (int code, _, string error) = await RunAsync(["store", $"--label=Saffron spike {kind}/{id}", .. Attributes(kind, id)], secret, ct);
        if (code != 0) throw Classify(error);
    }

    public async Task<bool> DeleteAsync(string kind, string id, CancellationToken ct)
    {
        (int code, _, string error) = await RunAsync(["clear", .. Attributes(kind, id)], null, ct);
        if (code != 0 && error.Length > 0) throw Classify(error);
        return code == 0;
    }

    private static string[] Attributes(string kind, string id) => ["service", Names.Service, "kind", kind, "id", id];

    private static SecretStoreException Classify(string error) => new(
        error.Contains("locked", StringComparison.OrdinalIgnoreCase) || error.Contains("dismissed", StringComparison.OrdinalIgnoreCase) ? SecretFailure.LockedOrDismissed
        : error.Contains("connect", StringComparison.OrdinalIgnoreCase) || error.Contains("ServiceUnknown") || error.Contains("autolaunch") || error.Contains("not provided") ? SecretFailure.Unavailable
        : SecretFailure.Other, error.Trim());

    private static async Task<(int, string, string)> RunAsync(string[] arguments, string? stdin, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("secret-tool") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardInputEncoding = new UTF8Encoding(false) };
        foreach (string a in arguments) psi.ArgumentList.Add(a);
        Process process;
        try { process = Process.Start(psi)!; }
        catch (System.ComponentModel.Win32Exception ex) { throw new SecretStoreException(SecretFailure.Unavailable, "secret-tool: " + ex.Message); }
        using (process)
        {
            if (stdin is not null) await process.StandardInput.WriteAsync(stdin.AsMemory(), ct);
            process.StandardInput.Close();
            Task<string> output = process.StandardOutput.ReadToEndAsync(ct), error = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            return (process.ExitCode, await output, await error);
        }
    }
}
