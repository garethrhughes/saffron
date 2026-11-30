// s5-store <libsecret|secret-tool> selftest            store, read back, delete, read again (dummy value)
// s5-store <libsecret|secret-tool> set <kind> <id>     value from standard input
// s5-store <libsecret|secret-tool> get <kind> <id>     prints only the length, never the value
// s5-store <libsecret|secret-tool> del <kind> <id>
using System.Diagnostics;
using S5;

ISecretStore store = args[0] == "libsecret" ? new LibsecretStore() : new SecretToolStore();
var clock = Stopwatch.StartNew();
try
{
    switch (args[1])
    {
        case "selftest":
            string id = "selftest-" + Environment.ProcessId, dummy = "dummy-" + Guid.NewGuid().ToString("N") + "-é✓";
            await store.SetAsync("dummy", id, dummy, default);
            Console.WriteLine($"set ok ({clock.ElapsedMilliseconds} ms)");
            string? back = await store.GetAsync("dummy", id, default);
            Console.WriteLine($"get ok, round-trips exactly: {back == dummy} ({clock.ElapsedMilliseconds} ms)");
            Console.WriteLine($"delete returned {await store.DeleteAsync("dummy", id, default)} ({clock.ElapsedMilliseconds} ms)");
            Console.WriteLine($"get after delete is null: {await store.GetAsync("dummy", id, default) is null}");
            Console.WriteLine($"delete of a missing item returned {await store.DeleteAsync("dummy", id, default)}");
            break;
        case "set":
            await store.SetAsync(args[2], args[3], Console.In.ReadToEnd(), default);
            Console.WriteLine("set ok");
            break;
        case "get":
            string? value = await store.GetAsync(args[2], args[3], default);
            Console.WriteLine(value is null ? "get: no such item" : $"get ok len={value.Length}");
            break;
        case "del":
            Console.WriteLine($"delete returned {await store.DeleteAsync(args[2], args[3], default)}");
            break;
    }
    return 0;
}
catch (SecretStoreException ex)
{
    Console.WriteLine($"FAILED CLEANLY after {clock.ElapsedMilliseconds} ms -> {ex.Message}");
    return 10 + (int)ex.Failure;
}
