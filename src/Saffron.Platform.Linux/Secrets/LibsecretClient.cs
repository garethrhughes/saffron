using System.Runtime.InteropServices;
using System.Text;
using Saffron.Contracts.Hosting;
using Saffron.Core.Secrets;

namespace Saffron.Platform.Linux.Secrets;

/// <summary>
/// libsecret through source-generated P/Invoke (spike S5: works as a NativeAOT binary, no child process, no
/// package). Only the non-varargs functions are bound; the attributes go in a glib hash table. Items carry
/// <c>service=saffron</c>, <c>kind</c> and <c>id</c> under the schema name <c>secret-tool</c> also writes, so
/// the two see the same items.
/// </summary>
public sealed unsafe partial class LibsecretClient : ISecretServiceClient
{
    public const string Service = AppIdentity.SecretService;

    private const string Secret = "libsecret-1.so.0";
    private const string GLib = "libglib-2.0.so.0";
    private const string GObject = "libgobject-2.0.so.0";
    private const string Gio = "libgio-2.0.so.0";
    private const string SchemaName = "org.freedesktop.Secret.Generic";
    private const string DefaultAlias = "default";
    private const int SchemaDontMatchName = 1 << 1;
    private const int SearchAll = 1 << 1;
    private const int ServiceLoadCollections = 1 << 2;
    private const string UnknownDomain = "unknown";

    [StructLayout(LayoutKind.Sequential)]
    private struct GError
    {
        public uint Domain;
        public int Code;
        public byte* Message;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GList
    {
        public nint Data;
        public GList* Next;
        public GList* Prev;
    }

    public NativeResult<string?> Lookup(SecretKey key, CancellationToken cancellationToken) => With(key, (schema, attributes, cancellable, _) =>
    {
        GError* error = null;
        nint found = secret_password_lookupv_sync(schema, attributes, cancellable, &error);
        if (Taken(error) is NativeError failed)
        {
            return NativeResult.Failed<string?>(failed);
        }

        if (found == 0)
        {
            return NativeResult.Ok<string?>(null);
        }

        try
        {
            return NativeResult.Ok<string?>(Marshal.PtrToStringUTF8(found));
        }
        finally
        {
            // libsecret wipes the buffer as it frees it.
            secret_password_free(found);
        }
    }, cancellationToken);

    public NativeResult<bool> Store(SecretKey key, string value, string label, CancellationToken cancellationToken) => With(key, (schema, attributes, cancellable, pin) =>
    {
        GError* error = null;
        byte[] bytes = Encoding.UTF8.GetBytes(value + "\0");
        int stored;
        try
        {
            fixed (byte* password = bytes)
            {
                stored = secret_password_storev_sync(schema, attributes, 0, pin(label), (nint)password, cancellable, &error);
            }
        }
        finally
        {
            Array.Clear(bytes);
        }

        return Taken(error) is NativeError failed ? NativeResult.Failed<bool>(failed) : NativeResult.Ok<bool>(stored != 0);
    }, cancellationToken);

    public NativeResult<bool> Clear(SecretKey key, CancellationToken cancellationToken) => With(key, (schema, attributes, cancellable, _) =>
    {
        GError* error = null;
        int removed = secret_password_clearv_sync(schema, attributes, cancellable, &error);
        return Taken(error) is NativeError failed ? NativeResult.Failed<bool>(failed) : NativeResult.Ok<bool>(removed != 0);
    }, cancellationToken);

    public NativeResult<MatchCounts> Search(SecretKey key, CancellationToken cancellationToken) => With(key, (schema, attributes, cancellable, _) =>
    {
        // No unlock flag and no load-secrets flag: nothing is prompted for and no value is read.
        GError* error = null;
        GList* items = secret_service_search_sync(0, schema, attributes, SearchAll, cancellable, &error);
        if (Taken(error) is NativeError failed)
        {
            return NativeResult.Failed<MatchCounts>(failed);
        }

        int unlocked = 0;
        int locked = 0;
        for (GList* item = items; item is not null; item = item->Next)
        {
            if (secret_item_get_locked(item->Data) != 0)
            {
                locked++;
            }
            else
            {
                unlocked++;
            }

            g_object_unref(item->Data);
        }

        g_list_free(items);
        return NativeResult.Ok<MatchCounts>(new MatchCounts(unlocked, locked));
    }, cancellationToken);

    public NativeResult<bool> IsDefaultCollectionLocked(CancellationToken cancellationToken) => With(new SecretKey(string.Empty, string.Empty), (_, _, cancellable, pin) =>
    {
        NativeResult<nint> collection = DefaultCollection(cancellable, pin);
        if (collection.Error is NativeError failed)
        {
            return NativeResult.Failed<bool>(failed);
        }

        if (collection.Value == 0)
        {
            // No default collection yet: the service makes one when the first item is stored.
            return NativeResult.Ok<bool>(false);
        }

        bool locked = secret_collection_get_locked(collection.Value) != 0;
        g_object_unref(collection.Value);
        return NativeResult.Ok<bool>(locked);
    }, cancellationToken);

    public NativeResult<bool> UnlockDefaultCollection(CancellationToken cancellationToken) => With(new SecretKey(string.Empty, string.Empty), (_, _, cancellable, pin) =>
    {
        NativeResult<nint> collection = DefaultCollection(cancellable, pin);
        if (collection.Error is NativeError failed)
        {
            return NativeResult.Failed<bool>(failed);
        }

        if (collection.Value == 0)
        {
            return NativeResult.Ok<bool>(true);
        }

        try
        {
            if (secret_collection_get_locked(collection.Value) == 0)
            {
                return NativeResult.Ok<bool>(true);
            }

            GError* error = null;
            GList* objects = g_list_append(null, collection.Value);
            int unlocked = secret_service_unlock_sync(0, objects, cancellable, null, &error);
            g_list_free(objects);
            return Taken(error) is NativeError unlockFailed ? NativeResult.Failed<bool>(unlockFailed) : NativeResult.Ok<bool>(unlocked > 0);
        }
        finally
        {
            g_object_unref(collection.Value);
        }
    }, cancellationToken);

    private static NativeResult<nint> DefaultCollection(nint cancellable, Func<string, nint> pin)
    {
        // The collection is found by the path the "default" alias reads as, among the service's collections.
        // (secret_collection_for_alias_sync gave nothing for gnome-keyring's login collection on a private bus,
        // which read as "not locked" and let a store show the unlock prompt.)
        GError* error = null;
        nint service = secret_service_get_sync(ServiceLoadCollections, cancellable, &error);
        if (Taken(error) is NativeError noService)
        {
            return NativeResult.Failed<nint>(noService);
        }

        try
        {
            nint path = secret_service_read_alias_dbus_path_sync(service, pin(DefaultAlias), cancellable, &error);
            if (Taken(error) is NativeError noAlias)
            {
                return NativeResult.Failed<nint>(noAlias);
            }

            if (path == 0)
            {
                return NativeResult.Ok<nint>(0);
            }

            string? aliased = Marshal.PtrToStringUTF8(path);
            g_free(path);
            nint found = 0;
            GList* collections = secret_service_get_collections(service);
            for (GList* entry = collections; entry is not null; entry = entry->Next)
            {
                if (found == 0 && string.Equals(Marshal.PtrToStringUTF8(g_dbus_proxy_get_object_path(entry->Data)), aliased, StringComparison.Ordinal))
                {
                    // The list's reference is kept for the caller, who releases it.
                    found = entry->Data;
                }
                else
                {
                    g_object_unref(entry->Data);
                }
            }

            g_list_free(collections);
            return NativeResult.Ok(found);
        }
        finally
        {
            g_object_unref(service);
        }
    }

    /// <summary>Builds the schema, the attribute table and a cancellable for one call, and frees them after it.</summary>
    private static T With<T>(SecretKey key, Func<nint, nint, nint, Func<string, nint>, T> call, CancellationToken cancellationToken)
    {
        List<nint> owned = [];
        nint Pin(string text)
        {
            nint pointer = Marshal.StringToCoTaskMemUTF8(text);
            owned.Add(pointer);
            return pointer;
        }

        nint glib = NativeLibrary.Load(GLib);
        nint hash = NativeLibrary.GetExport(glib, "g_str_hash");
        nint equal = NativeLibrary.GetExport(glib, "g_str_equal");
        nint types = g_hash_table_new(hash, equal);
        nint attributes = g_hash_table_new(hash, equal);
        nint schema = 0;
        nint cancellable = 0;
        try
        {
            foreach ((string name, string value) in (ReadOnlySpan<(string, string)>)[("service", Service), ("kind", key.Kind), ("id", key.Id)])
            {
                // 0 is SECRET_SCHEMA_ATTRIBUTE_STRING.
                _ = g_hash_table_insert(types, Pin(name), 0);
                _ = g_hash_table_insert(attributes, Pin(name), Pin(value));
            }

            // The library keeps one connection to the service with what it last read about each collection, and
            // nothing here runs the main loop that would keep that current. Dropping it before each call means
            // "locked" is always read from the service now, not remembered from an earlier call.
            secret_service_disconnect();
            schema = secret_schema_newv(Pin(SchemaName), SchemaDontMatchName, types);
            cancellable = g_cancellable_new();
            nint handle = cancellable;
            using CancellationTokenRegistration registration = cancellationToken.Register(() => g_cancellable_cancel(handle));
            return call(schema, attributes, cancellable, Pin);
        }
        finally
        {
            if (cancellable != 0)
            {
                g_object_unref(cancellable);
            }

            if (schema != 0)
            {
                secret_schema_unref(schema);
            }

            g_hash_table_unref(attributes);
            g_hash_table_unref(types);
            foreach (nint pointer in owned)
            {
                Marshal.FreeCoTaskMem(pointer);
            }
        }
    }

    /// <summary>Reads and frees a <c>GError</c>. Its message is not kept: it can name an item.</summary>
    private static NativeError? Taken(GError* error)
    {
        if (error is null)
        {
            return null;
        }

        string domain = Marshal.PtrToStringUTF8((nint)g_quark_to_string(error->Domain)) ?? UnknownDomain;
        int code = error->Code;
        g_error_free(error);
        return new NativeError(domain, code);
    }

    [LibraryImport(GLib)]
    private static partial nint g_hash_table_new(nint hash, nint equal);

    [LibraryImport(GLib)]
    private static partial int g_hash_table_insert(nint table, nint key, nint value);

    [LibraryImport(GLib)]
    private static partial void g_hash_table_unref(nint table);

    [LibraryImport(GLib)]
    private static partial void g_error_free(GError* error);

    [LibraryImport(GLib)]
    private static partial byte* g_quark_to_string(uint quark);

    [LibraryImport(GLib)]
    private static partial GList* g_list_append(GList* list, nint data);

    [LibraryImport(GLib)]
    private static partial void g_list_free(GList* list);

    [LibraryImport(GObject)]
    private static partial void g_object_unref(nint instance);

    [LibraryImport(Gio)]
    private static partial nint g_cancellable_new();

    [LibraryImport(Gio)]
    private static partial void g_cancellable_cancel(nint cancellable);

    [LibraryImport(Secret)]
    private static partial nint secret_schema_newv(nint name, int flags, nint attributeTypes);

    [LibraryImport(Secret)]
    private static partial void secret_schema_unref(nint schema);

    [LibraryImport(Secret)]
    private static partial int secret_password_storev_sync(nint schema, nint attributes, nint collection, nint label, nint password, nint cancellable, GError** error);

    [LibraryImport(Secret)]
    private static partial nint secret_password_lookupv_sync(nint schema, nint attributes, nint cancellable, GError** error);

    [LibraryImport(Secret)]
    private static partial int secret_password_clearv_sync(nint schema, nint attributes, nint cancellable, GError** error);

    [LibraryImport(Secret)]
    private static partial void secret_password_free(nint password);

    [LibraryImport(Secret)]
    private static partial GList* secret_service_search_sync(nint service, nint schema, nint attributes, int flags, nint cancellable, GError** error);

    [LibraryImport(Secret)]
    private static partial int secret_item_get_locked(nint item);

    [LibraryImport(Secret)]
    private static partial void secret_service_disconnect();

    [LibraryImport(Secret)]
    private static partial nint secret_service_get_sync(int flags, nint cancellable, GError** error);

    [LibraryImport(Secret)]
    private static partial nint secret_service_read_alias_dbus_path_sync(nint service, nint alias, nint cancellable, GError** error);

    [LibraryImport(Secret)]
    private static partial GList* secret_service_get_collections(nint service);

    [LibraryImport(Gio)]
    private static partial nint g_dbus_proxy_get_object_path(nint proxy);

    [LibraryImport(GLib)]
    private static partial void g_free(nint memory);

    [LibraryImport(Secret)]
    private static partial int secret_collection_get_locked(nint collection);

    [LibraryImport(Secret)]
    private static partial int secret_service_unlock_sync(nint service, GList* objects, nint cancellable, GList** unlocked, GError** error);
}
