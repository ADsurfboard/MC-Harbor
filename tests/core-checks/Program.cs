using System.Text;
using System.Text.Json.Nodes;
using MCHarbor.Core.Models;
using MCHarbor.Core.Services;

var checks = 0;
void Check(bool condition, string label) { if (!condition) throw new Exception("FAIL: " + label); Console.WriteLine("PASS: " + label); checks++; }
async Task Reject(Func<Task> operation, string label)
{ try { await operation(); } catch (Exception error) when (error is IOException or ArgumentException or FormatException) { Check(true, label); return; } throw new Exception("FAIL: " + label); }
var temporary = Path.Combine(Path.GetTempPath(), "mcharbor-core-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temporary);
try
{
    var env = new Dictionary<string, string?> { ["XDG_CONFIG_HOME"] = "relative", ["XDG_DATA_HOME"] = Path.Combine(temporary, "data") };
    var paths = HarborPaths.Resolve(temporary, key => env.GetValueOrDefault(key), temporary);
    Check(paths.Config == Path.Combine(temporary, ".config", "mcharbor") && paths.Data == Path.Combine(temporary, "data", "mcharbor"), "XDG absolute overrides and relative fallback");
    File.WriteAllText(Path.Combine(temporary, "MCHarbor.portable"), "");
    Check(HarborPaths.Resolve(temporary, _ => null, temporary).Portable, "portable marker selects writable application-adjacent data");
    File.Delete(Path.Combine(temporary, "MCHarbor.portable"));
    HarborHost.Configure(paths); paths.EnsureCreated();
    HarborHost.SetPreference("fixture", "中文 path"); Check(HarborHost.GetPreference("fixture") == "中文 path", "preference round trip preserves Unicode");
    var applicationOption = Array.IndexOf(args, "--backend-application"); var javaOption = Array.IndexOf(args, "--java");
    if (applicationOption >= 0 && javaOption >= 0)
    {
        HarborHost.Configure(paths with { Application = Path.GetFullPath(args[applicationOption + 1]) });
        try
        {
            var real = new NativeBridgeClient(Path.GetFullPath(args[javaOption + 1]));
            var platform = await real.InvokeAsync("platformInfo");
            Check(platform["javaVersion"]?.ToString().StartsWith("21.") == true, "production C# bridge reads real Java 21 JSON Lines result");
            var identity = await real.InvokeAsync("offlineAccount", new Dictionary<string, object?> { ["username"] = "HarborFixture" });
            Check(identity["metadata"]?["kind"]?.ToString() == "offline", "production C# bridge returns a real backend account");
            var failed = false;
            try { await real.InvokeAsync("offlineAccount", new Dictionary<string, object?> { ["username"] = "中文" }); }
            catch (IOException error) { failed = error.Message.Contains("离线用户名无效"); }
            Check(failed, "production C# bridge preserves UTF-8 backend error text");
        }
        finally { HarborHost.Configure(paths); }
    }
    var atomic = Path.Combine(paths.Data, "atomic.json"); AtomicFile.Write(atomic, Encoding.UTF8.GetBytes("first")); AtomicFile.Write(atomic, Encoding.UTF8.GetBytes("second"));
    Check(File.ReadAllText(atomic) == "second" && !Directory.EnumerateFiles(paths.Data, "*.partial").Any(), "atomic replacement leaves no partial files");
    using var secrets = new SessionSecretStore(); var accounts = new AccountRepository(secrets);
    var serialized = new JsonObject
    {
        ["metadata"] = new JsonObject { ["id"] = "test-account", ["name"] = "Fixture", ["uuid"] = "test-uuid", ["kind"] = "microsoft" },
        ["hmclMetadata"] = new JsonObject { ["id"] = "test-account", ["type"] = "microsoft" },
        ["privateData"] = new JsonObject { ["refreshToken"] = "synthetic-secret-not-a-real-token" }
    };
    var account = await accounts.SaveAsync(serialized);
    Check((await accounts.LoadPayloadAsync(account))?["privateData"]?["refreshToken"]?.GetValue<string>() == "synthetic-secret-not-a-real-token", "account payload survives secret-store round trip");
    Check(!File.ReadAllText(Path.Combine(paths.Config, "accounts.json")).Contains("synthetic-secret"), "account metadata never contains credentials");
    var payload = await accounts.ExportPayloadAsync([account]);
    var encrypted = AccountMigrationBundle.Encrypt(payload, "fixture-passphrase-123");
    var restored = AccountMigrationBundle.Decrypt(encrypted, "fixture-passphrase-123");
    Check(restored["accounts"]?.AsArray().Count == 1 && !Encoding.UTF8.GetString(encrypted).Contains("synthetic-secret"), "migration v1 authenticated encryption round trip");
    await Reject(() => { AccountMigrationBundle.Decrypt(encrypted, "incorrect-passphrase-123"); return Task.CompletedTask; }, "migration rejects incorrect passphrase");
    var tampered = JsonNode.Parse(encrypted)!.AsObject(); tampered["tag"] = Convert.ToBase64String(new byte[16]);
    await Reject(() => { AccountMigrationBundle.Decrypt(Encoding.UTF8.GetBytes(tampered.ToJsonString()), "fixture-passphrase-123"); return Task.CompletedTask; }, "migration rejects tampered authentication tag");
    await accounts.RemoveAsync(account); Check(accounts.ReadAll().Count == 0 && await secrets.ReadAsync("account:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(account.Id)))) is null, "account removal clears metadata and secret");
    var root = Path.Combine(temporary, "game 中文"); var versionRoot = Path.Combine(root, "versions", "Fixture"); Directory.CreateDirectory(versionRoot);
    File.WriteAllText(Path.Combine(versionRoot, "Fixture.json"), "{\"id\":\"Fixture\",\"gameVersion\":\"1.20.1\",\"libraries\":[]}");
    HarborHost.SetPreference("gameRoot", root);
    var games = InstanceScanner.Scan(root); Check(games.Count == 1 && games[0].Version == "1.20.1", "production instance scanner reads isolated Unicode game library");
    InstancePreferences.Set(games[0], "name", "First library");
    var otherLibrary = games[0] with { Directory = Path.Combine(temporary, "other", "versions", games[0].Id) };
    Check(InstancePreferences.Get(games[0], "name") == "First library" && InstancePreferences.Get(otherLibrary, "name") == "", "same-named instances in different libraries keep separate preferences");
    var modRoot = Path.Combine(games[0].RunDirectory, "mods"); Directory.CreateDirectory(modRoot); var mod = Path.Combine(modRoot, "fixture.jar"); File.WriteAllText(mod, "fixture");
    InstanceFiles.Toggle(games[0], mod); Check(File.Exists(mod + ".disabled"), "resource disable preserves bytes under suffix");
    InstanceFiles.Toggle(games[0], mod + ".disabled"); Check(File.ReadAllText(mod) == "fixture", "resource enable round trip preserves bytes");
    await Reject(() => { InstanceFiles.Child(root, Path.Combine(temporary, "outside")); return Task.CompletedTask; }, "filesystem operation rejects path outside selected root");
    var backend = new FixtureBridge(); var launcher = new LauncherService(accounts, backend);
    var offline = serialized.DeepClone().AsObject(); offline["metadata"]!["kind"] = "offline"; offline["privateData"] = new JsonObject();
    var local = await accounts.SaveAsync(offline); HarborHost.SetPreference("selectedAccount", local.Id);
    var launch = launcher.LaunchAsync(games[0], null, CancellationToken.None);
    await backend.Started.Task;
    var staging = Path.Combine(paths.Data, "staging", "queued"); Directory.CreateDirectory(staging);
    var queuedFile = Path.Combine(staging, "queued.jar"); File.WriteAllText(queuedFile, "queued-fixture");
    var queue = new ResourceInstallQueue(launcher); var pending = await queue.EnqueueAsync(games[0], "mods", [queuedFile], "Queued fixture", CancellationToken.None);
    Check(!await queue.CommitAsync(pending.Id, CancellationToken.None) && File.Exists(queuedFile), "resource download waits for game exit without mutating instance");
    await Reject(() => launcher.WriteInstanceAsync(games[0], () => Task.FromResult(true)), "running instance blocks resource mutation");
    await Reject(() => launcher.LaunchAsync(games[0], null, CancellationToken.None), "shared run directory cannot launch twice");
    backend.Finished.TrySetResult(); await launch;
    Check(!launcher.AnyRunning && await launcher.WriteInstanceAsync(games[0], () => Task.FromResult(true)), "game exit releases run-directory gate");
    Check(await queue.CommitAsync(pending.Id, CancellationToken.None) && File.ReadAllText(Path.Combine(modRoot, "queued.jar")) == "queued-fixture" && queue.Read().Length == 0, "queued resources commit and clear manifest after game exit");
    var changed = Path.Combine(staging, "changed.jar"); File.WriteAllText(changed, "initial");
    var invalid = await queue.EnqueueAsync(games[0], "mods", [changed], "Tampered fixture", CancellationToken.None); File.WriteAllText(changed, "tampered");
    await Reject(async () => { await queue.CommitAsync(invalid.Id, CancellationToken.None); }, "queued file hash prevents tampered installation");
    Check(!File.Exists(Path.Combine(modRoot, "changed.jar")), "tampered queue leaves instance unchanged"); await queue.CancelAsync(invalid.Id, CancellationToken.None);
    if (OperatingSystem.IsLinux())
    {
        await using var primary = SingleInstanceHost.Acquire() ?? throw new IOException("Primary fixture did not acquire instance lease.");
        Check(SingleInstanceHost.Acquire() is null, "single instance lease rejects duplicate primary");
        var activated = new TaskCompletionSource<string?>(); primary.SetActivationHandler(id => activated.TrySetResult(id));
        await SingleInstanceHost.ForwardAsync("Fixture", CancellationToken.None);
        Check(await activated.Task.WaitAsync(TimeSpan.FromSeconds(3)) == "Fixture", "Unix socket delivers activation with receipt");
    }
    if (OperatingSystem.IsLinux())
    {
        // Keep a request active so disposal must await the socket server.
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing = SingleInstanceHost.Acquire() ?? throw new IOException("Closing fixture did not acquire lease.");
        closing.SetActivationHandler(_ => { entered.TrySetResult(); release.Wait(TimeSpan.FromSeconds(10)); });
        var request = SingleInstanceHost.ForwardAsync("Closing fixture", CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var stoppedUi = new StoppedUiContext(); var previousContext = SynchronizationContext.Current; Task disposal;
        SynchronizationContext.SetSynchronizationContext(stoppedUi);
        try { disposal = closing.DisposeAsync().AsTask(); }
        finally { SynchronizationContext.SetSynchronizationContext(previousContext); release.Set(); }
        var completed = await Task.WhenAny(disposal, Task.Delay(TimeSpan.FromSeconds(3))) == disposal;
        stoppedUi.Drain(); await disposal.WaitAsync(TimeSpan.FromSeconds(3));
        try { await request; } catch (Exception error) when (error is IOException or System.Net.Sockets.SocketException) { }
        Check(completed, "single instance shutdown completes after the UI dispatcher stops");
    }
    Check(MinecraftAddress.Parse("[::1]:25565") == "[::1]:25565", "Minecraft IPv6 address parsing");
    Check(ResourceCatalog.KnownQuery("机械动力") == "Create" && ResourceCatalog.KnownQuery(" some mod ") == "some mod", "catalog Chinese aliases preserve arbitrary search text");
    await Reject(() => { MinecraftAddress.Parse("https://invalid.example/"); return Task.CompletedTask; }, "Minecraft address rejects URL syntax");
    var measured = await InstanceFiles.MeasureAsync(root, CancellationToken.None); Check(measured.Files >= 2 && measured.Bytes > 0, "directory measurement reads actual fixture files");
    Console.WriteLine($"{checks} core checks passed.");
}
finally
{
    if (!Path.GetFullPath(temporary).StartsWith(Path.GetFullPath(Path.GetTempPath()), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) throw new IOException("Unexpected fixture directory.");
    Directory.Delete(temporary, recursive: true);
}

sealed class FixtureBridge : IBridgeClient
{
    public TaskCompletionSource Started { get; } = new();
    public TaskCompletionSource Finished { get; } = new();
    public async Task<JsonObject> InvokeAsync(string command, IReadOnlyDictionary<string, object?>? arguments = null, Action<JsonObject>? onEvent = null, CancellationToken cancellationToken = default)
    {
        if (command != "launch") throw new IOException("Unexpected fixture command.");
        onEvent?.Invoke(new JsonObject { ["event"] = "launched", ["pid"] = 123 }); Started.TrySetResult(); await Finished.Task;
        return new JsonObject { ["exitCode"] = 0 };
    }
}

sealed class StoppedUiContext : SynchronizationContext
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _pending = new();
    public override void Post(SendOrPostCallback callback, object? state) => _pending.Enqueue((callback, state));
    public void Drain() { while (_pending.TryDequeue(out var item)) item.Callback(item.State); }
}
