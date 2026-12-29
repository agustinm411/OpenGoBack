// SPDX-License-Identifier: GPL-2.0-only
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace OpenGoBack.Core;

/// <summary>
/// Operaciones para interfaces externas. Protocolo de una línea JSON por mensaje:
/// {"id":1,"method":"…","params":{…}} → {"id":1,"result":…}, {"id":1,"error":{"code","message"}} o {"id":1,"progress":{…}}.
/// </summary>
public sealed class Api(string? dataDir)
{
    public static string Version { get; } =
        typeof(Api).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";

    private readonly ConcurrentDictionary<long, CancellationTokenSource> _running = new();

    public static Status GetStatus(Repository r) => new(Version, r.Dir, r.Platform.IsElevated, Daemon.IsRunning(r), r.IsConfigured,
        (int)r.Db.Scalar("SELECT count(*) FROM snapshots"), r.StoreBytes(), SnapshotEngine.Space(r.Dir).Free,
        r.Db.Query("SELECT max(created) FROM snapshots", x => x.IsNull(0) ? (DateTime?)null : Repository.FromMs(x.Long(0)))[0],
        BootRecovery.Installed, r.LoadPending()?.Snapshot ?? 0);

    public static string DaemonText(Status s) => I18n.T(!s.DaemonRunning ? "status.daemonOff" : s.Configured ? "status.daemonOn" : "status.daemonWaiting");

    private static JsonNode? J<T>(T v, JsonTypeInfo<T> t) => JsonSerializer.SerializeToNode(v, t);

    public JsonNode? Call(string method, JsonObject p, Action<Progress>? progress, CancellationToken ct)
    {
        using var r = new Repository(dataDir);
        var g = OgbJson.Default;
        long L(string k) => p[k]?.GetValue<long>() ?? throw new OgbException("param", k);
        string S(string k) => p[k]?.GetValue<string>() ?? "";
        RestoreOptions O() => p.Deserialize(g.RestoreOptions) ?? throw new OgbException("param", "options");
        switch (method)
        {
            case "status": return J(GetStatus(r), g.Status);
            case "config.get": return J(r.LoadConfig(), g.Config);
            case "config.set":
                r.SaveConfig(p.Deserialize(g.Config) ?? throw new OgbException("param", "config"));
                return J(r.LoadConfig(), g.Config);
            case "snapshots.list": return J(r.Snapshots(), g.ListSnapshot);
            case "snapshots.create": return J(new SnapshotEngine(r).Create(S("label"), "manual", progress, ct)!, g.Snapshot);
            case "snapshots.update":
                r.UpdateSnapshot(L("id"), S("label"), p["pinned"]?.GetValue<bool>() ?? false);
                return J(r.GetSnapshot(L("id")), g.Snapshot);
            case "snapshots.delete": return J(r.Delete([L("id")]), g.PruneResult);
            case "snapshots.skipped": return J(r.Skipped(L("id")), g.ListSkippedItem);
            case "snapshots.diff": return J(r.Diff(L("from"), L("to")), g.ListDiffItem);
            case "files.list": return J(r.ListFiles(L("snapshot"), S("path")), g.ListFileItem);
            case "files.search": return J(r.Search(L("snapshot"), S("text")), g.ListFileItem);
            case "files.history": return J(r.History(S("path")), g.ListFileVersion);
            case "restore.plan": return J(new RestoreEngine(r).Plan(O(), progress, ct), g.RestorePlan);
            case "restore.run": return J(new RestoreEngine(r).Run(O(), progress, ct), g.RestoreResult);
            case "changes.list": return J(r.Changes(S("filter")), g.ListChangeEvent);
            case "operations.list": return J(r.Operations(), g.ListOperation);
            case "verify": return J(r.Verify(progress, ct), g.VerifyResult);
            case "prune": return J(r.Prune(r.LoadConfig()), g.PruneResult);
            case "boot.schedule":
                BootRecovery.Schedule(r, new PendingBoot { Snapshot = L("snapshot"), Mirror = p["mirror"]?.GetValue<bool>() ?? true });
                return J(GetStatus(r), g.Status);
            case "boot.install": BootRecovery.Install(r); return J(GetStatus(r), g.Status);
            case "boot.cancel": BootRecovery.Cancel(r); return J(GetStatus(r), g.Status);
            default: throw new OgbException("method", method);
        }
    }

    public void Serve(TextReader input, TextWriter output)
    {
        var gate = new Lock();
        void Send(JsonObject o) { lock (gate) { output.WriteLine(o.ToJsonString()); output.Flush(); } }
        var tasks = new ConcurrentDictionary<long, Task>();

        while (input.ReadLine() is { } line)
        {
            if (line.Length == 0) continue;
            long id = 0;
            try
            {
                var m = JsonNode.Parse(line)!.AsObject();
                id = m["id"]!.GetValue<long>();
                var method = m["method"]!.GetValue<string>();
                var p = m["params"]?.DeepClone().AsObject() ?? [];
                if (method == "cancel")
                {
                    if (_running.TryGetValue(p["id"]!.GetValue<long>(), out var c)) c.Cancel();
                    Send(new() { ["id"] = id, ["result"] = true });
                    continue;
                }
                if (method == "language")
                {
                    I18n.Use(p["language"]!.GetValue<string>());
                    Send(new() { ["id"] = id, ["result"] = I18n.Current });
                    continue;
                }
                long me = id;
                var cts = _running[me] = new CancellationTokenSource();
                tasks[me] = Task.Run(() =>
                {
                    var last = DateTime.MinValue;
                    void Report(Progress x)
                    {
                        if ((DateTime.UtcNow - last).TotalMilliseconds < 150) return;
                        last = DateTime.UtcNow;
                        Send(new() { ["id"] = me, ["progress"] = J(x, OgbJson.Default.Progress) });
                    }
                    try { Send(new() { ["id"] = me, ["result"] = Call(method, p, Report, cts.Token) }); }
                    catch (OperationCanceledException) { SendError(me, "cancelled", I18n.T("err.cancelled")); }
                    catch (OgbException e) { SendError(me, e.Code, e.Message); }
                    catch (Exception e) { SendError(me, "internal", e.Message); }
                    finally { _running.TryRemove(me, out _); tasks.TryRemove(me, out _); }
                });
            }
            catch (Exception e) when (e is JsonException or NullReferenceException or InvalidOperationException or FormatException)
            {
                SendError(id, "protocol", e.Message);
            }
        }
        // La interfaz se cerró: se cancela lo pendiente de forma ordenada.
        foreach (var c in _running.Values) c.Cancel();
        Task.WaitAll(tasks.Values.ToArray());

        void SendError(long id, string code, string msg) =>
            Send(new() { ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = msg } });
    }
}
