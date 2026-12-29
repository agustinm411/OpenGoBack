// SPDX-License-Identifier: GPL-2.0-only
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using OpenGoBack.Core;
using static OpenGoBack.Core.I18n;

namespace OpenGoBack.Cli;

internal static class Program
{
    private sealed class UsageException(string message) : Exception(message);

    private static bool _json;

    private static int Main(string[] argv)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        string? data = null, lang = null, root = null, to = null;
        bool yes = false, keepNew = false, mirror = false, noSafety = false, service = false;
        var a = new List<string>();
        try
        {
            I18n.Use("auto");
            bool literal = false;
            for (int i = 0; i < argv.Length; i++)
            {
                string Next() => ++i < argv.Length ? argv[i] : throw new UsageException(T("cli.missing", argv[i - 1]));
                if (literal) { a.Add(argv[i]); continue; }
                switch (argv[i])
                {
                    case "--": literal = true; break;
                    case "--data": data = Next(); break;
                    case "--lang": lang = Next(); break;
                    case "--root": root = Next(); break;
                    case "--to": to = Next(); break;
                    case "--json": _json = true; break;
                    case "--yes" or "-y": yes = true; break;
                    case "--keep-new": keepNew = true; break;
                    case "--mirror": mirror = true; break;
                    case "--no-safety": noSafety = true; break;
                    case "--service": service = true; break;
                    case "--help" or "-h": a.Insert(0, "help"); break;
                    case "--version": a.Insert(0, "version"); break;
                    case var o when o.StartsWith("--"): throw new UsageException(T("cli.unknown", o));
                    default: a.Add(argv[i]); break;
                }
            }
            if (lang != null) I18n.Use(lang);
            var cmd = a.Count == 0 ? "help" : a[0];
            if (cmd == "help") { Console.WriteLine($"OpenGoBack {Api.Version}\n{T("app.tagline")}\n\n{T("cli.usage")}\n\n{T("cli.help")}"); return 0; }
            if (cmd == "version") { Console.WriteLine(Api.Version); return 0; }

            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
            using var term = OperatingSystem.IsWindows() ? null : PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; cts.Cancel(); });

            if (cmd == "recovery") return Recovery.Run(root ?? throw new UsageException(T("cli.missing", "--root")), data, lang);
            if (cmd == "serve") { new Api(data).Serve(new StreamReader(Console.OpenStandardInput(), Encoding.UTF8), new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false))); return 0; }

            using var r = new Repository(data);
            if (lang == null) I18n.Use(r.LoadConfig().Language);
            if (cmd == "daemon")
            {
                LowPriority();
                if (service && OperatingSystem.IsWindows()) { WindowsService.Start(new Daemon(r)); return 0; }
                new Daemon(r).Run(cts.Token, m => Console.WriteLine(m));
                return 0;
            }
            return Run(r, cmd, a.Skip(1).ToArray(), new Opts(to, yes, keepNew, mirror, noSafety), cts.Token);
        }
        catch (UsageException e) { Console.Error.WriteLine(e.Message); return 2; }
        catch (OperationCanceledException) { Console.Error.WriteLine(T("err.cancelled")); return 130; }
        catch (Exception e) when (e is OgbException or SqliteException or IOException or UnauthorizedAccessException) { Console.Error.WriteLine(e.Message); return 1; }
    }

    private sealed record Opts(string? To, bool Yes, bool KeepNew, bool Mirror, bool NoSafety);

    private static void LowPriority()
    {
        try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or PlatformNotSupportedException) { /* no es indispensable */ }
    }

    private static bool Json<T>(T v, JsonTypeInfo<T> t)
    {
        if (_json) Console.WriteLine(JsonSerializer.Serialize(v, t));
        return _json;
    }

    private static int Run(Repository r, string cmd, string[] a, Opts o, CancellationToken ct)
    {
        var g = OgbJson.Default;
        string Arg(int i, string name) => i < a.Length ? a[i] : throw new UsageException(T("cli.missing", name));
        long Id(int i) => long.TryParse(Arg(i, T("col.id")), out var n) ? n : throw new UsageException(T("err.param", a[i]));
        switch (cmd)
        {
            case "status":
                var st = Api.GetStatus(r);
                if (!Json(st, g.Status)) foreach (var l in StatusLines(st)) Console.WriteLine(l);
                return 0;
            case "create":
                var s = new SnapshotEngine(r).Create(string.Join(' ', a), "manual", null, ct)!;
                if (Json(s, g.Snapshot)) return 0;
                Console.WriteLine(T("points.created", s.Id, s.Files, s.Changes));
                if (s.Skipped > 0)
                {
                    Console.WriteLine(T("points.skipped", s.Skipped));
                    foreach (var k in r.Skipped(s.Id)) Console.WriteLine($"  {k.Path}: {k.Reason}");
                }
                return 0;
            case "list":
                var list = r.Snapshots();
                if (Json(list, g.ListSnapshot)) return 0;
                if (list.Count == 0) Console.WriteLine(T("status.empty"));
                foreach (var x in list) Console.WriteLine(PointLine(x));
                return 0;
            case "files":
                Print(r.ListFiles(Id(0), a.Length > 1 ? PathRules.Normalize(a[1]) : ""));
                return 0;
            case "search": Print(r.Search(Id(0), Arg(1, T("col.name")))); return 0;
            case "history":
                var h = r.History(PathRules.Normalize(Path.GetFullPath(Arg(0, T("col.path")))));
                if (!Json(h, g.ListFileVersion)) foreach (var v in h) Console.WriteLine($"{v.Snapshot}  {Date(v.ModifiedUtc)}  {Size(v.Size)}");
                return 0;
            case "diff":
                var d = r.Diff(Id(0), Id(1));
                if (Json(d, g.ListDiffItem)) return 0;
                if (d.Count == 0) Console.WriteLine(T("points.noDiff"));
                foreach (var x in d) Console.WriteLine($"{T("change." + x.Kind)}: {x.Path}");
                return 0;
            case "plan" or "restore":
                var opt = new RestoreOptions
                {
                    Snapshot = Id(0), Paths = a.Skip(1).Select(Path.GetFullPath).ToArray(), Target = o.To == null ? null : Path.GetFullPath(o.To),
                    Mirror = o.Mirror || (a.Length == 1 && !o.KeepNew), Safety = !o.NoSafety,
                };
                if (cmd == "plan" || !o.Yes)
                {
                    var p = new RestoreEngine(r).Plan(opt, null, ct);
                    if (Json(p, g.RestorePlan)) return 0;
                    PrintPlan(p);
                    if (cmd == "plan") return 0;
                    Console.Error.WriteLine(T("cli.confirm"));
                    return 2;
                }
                var res = new RestoreEngine(r).Run(opt, null, ct);
                if (!Json(res, g.RestoreResult)) PrintResult(res);
                return res.Errors.Length == 0 ? 0 : 1;
            case "boot-restore":
                BootRecovery.Schedule(r, new PendingBoot { Snapshot = Id(0), Mirror = !o.KeepNew, Safety = !o.NoSafety });
                Console.WriteLine(T("restore.bootDone", a[0]));
                return 0;
            case "boot-install": BootRecovery.Install(r); Console.WriteLine(T("boot.installed")); return 0;
            case "boot-cancel": BootRecovery.Cancel(r); return 0;
            case "pin" or "unpin": r.UpdateSnapshot(Id(0), r.GetSnapshot(Id(0)).Label, cmd == "pin"); return 0;
            case "delete" or "prune":
                if (cmd == "delete") Id(0);
                var pr = cmd == "prune" ? r.Prune(r.LoadConfig()) : r.Delete(Enumerable.Range(0, a.Length).Select(Id).ToArray());
                if (!Json(pr, g.PruneResult)) Console.WriteLine(T("points.deleted", pr.Snapshots, Size(pr.FreedBytes)));
                return 0;
            case "changes":
                var ch = r.Changes(string.Join(' ', a));
                if (!Json(ch, g.ListChangeEvent))
                    foreach (var c in ch) Console.WriteLine($"{Date(c.Utc)}  {T("change." + c.Kind)}: {c.Path}{(c.OldPath == null ? "" : ", " + T("log.renamedFrom", c.OldPath))}");
                return 0;
            case "log":
                var ops = r.Operations();
                if (!Json(ops, g.ListOperation))
                    foreach (var x in ops) Console.WriteLine($"{Date(x.Utc)}  {T("op." + x.Kind)}. {T(x.Ok ? "log.okYes" : "log.okNo")}. {x.Detail}");
                return 0;
            case "verify":
                var vr = r.Verify(null, ct);
                if (Json(vr, g.VerifyResult)) return vr.Damaged.Length == 0 ? 0 : 1;
                Console.WriteLine(vr.Damaged.Length == 0 ? T("verify.ok", vr.Objects, Size(vr.Bytes)) : T("verify.bad", vr.Damaged.Length));
                foreach (var f in vr.AffectedFiles) Console.WriteLine("  " + f);
                return vr.Damaged.Length == 0 ? 0 : 1;
            case "config":
                if (a.Length > 0) SetConfig(r, a);
                var node = JsonSerializer.SerializeToNode(r.LoadConfig(), g.Config)!.AsObject();
                if (_json) Console.WriteLine(node.ToJsonString());
                else foreach (var (k, v) in node) Console.WriteLine($"{k}: {(v is JsonArray arr ? string.Join(", ", arr.Select(x => x!.ToString())) : v)}");
                return 0;
            default: throw new UsageException(T("cli.unknown", cmd));
        }
    }

    private static void SetConfig(Repository r, string[] a)
    {
        var o = JsonSerializer.SerializeToNode(r.LoadConfig(), OgbJson.Default.Config)!.AsObject();
        var key = o.Select(k => k.Key).FirstOrDefault(k => k.Equals(a[0], StringComparison.OrdinalIgnoreCase)) ?? throw new UsageException(T("err.param", a[0]));
        if (o[key] is JsonArray) o[key] = new JsonArray(a.Skip(1).Select(v => (JsonNode)JsonValue.Create(v)).ToArray());
        else
        {
            if (a.Length != 2) throw new UsageException(T("cli.missing", key));
            o[key] = o[key]!.GetValueKind() switch
            {
                JsonValueKind.Number => long.TryParse(a[1], out var n) ? n : throw new UsageException(T("set.number", key)),
                JsonValueKind.True or JsonValueKind.False => bool.TryParse(a[1], out var b) ? b : throw new UsageException(T("err.param", "true/false")),
                _ => JsonValue.Create(a[1]),
            };
        }
        Config c;
        try { c = o.Deserialize(OgbJson.Default.Config)!; }
        catch (JsonException) { throw new UsageException(T("err.param", key)); }
        r.SaveConfig(c);
    }

    internal static IEnumerable<string> StatusLines(Status s)
    {
        yield return s.Snapshots == 0 ? T("status.empty") : T("status.summary", s.Snapshots, Date(s.LastSnapshotUtc!.Value), Size(s.StoreBytes), Size(s.FreeBytes));
        yield return T(s.DaemonRunning ? "status.daemonOn" : "status.daemonOff");
        if (s.PendingBootRestore > 0) yield return T("status.pending", s.PendingBootRestore);
    }

    internal static string PointLine(Snapshot x) =>
        $"{x.Id}  {Date(x.CreatedUtc)}  {T("kind." + x.Kind)}{(x.Pinned ? ", " + T("col.pinned") : "")}. {T("col.changes")}: {x.Changes}. {x.Label}".TrimEnd();

    private static void Print(List<FileItem> items)
    {
        if (Json(items, OgbJson.Default.ListFileItem)) return;
        foreach (var i in items) Console.WriteLine($"{T("type." + i.Type)}  {Date(i.ModifiedUtc)}  {(i.Type == "f" ? Size(i.Size) + "  " : "")}{i.Path}");
    }

    internal static void PrintPlan(RestorePlan p, int max = int.MaxValue)
    {
        if (p.Items.Length == 0) { Console.WriteLine(T("restore.nothing")); return; }
        foreach (var i in p.Items.Take(max)) Console.WriteLine($"{T("action." + i.Action)}: {i.Path}");
        if (p.Items.Length > max) Console.WriteLine(T("restore.planMore", max, p.Items.Length));
        Console.WriteLine(T("restore.summary", p.Create, p.Replace, p.Meta, p.Delete, Size(p.Bytes)));
    }

    internal static void PrintResult(RestoreResult r)
    {
        Console.WriteLine(T("restore.done", r.Restored, r.Deleted));
        if (r.PendingReboot > 0) Console.WriteLine(T("restore.pending", r.PendingReboot));
        if (r.SafetySnapshot > 0) Console.WriteLine(T("restore.safetyDone", r.SafetySnapshot));
        if (r.Errors.Length == 0) return;
        Console.WriteLine(T("restore.errors", r.Errors.Length));
        foreach (var e in r.Errors.Take(50)) Console.WriteLine("  " + e);
    }
}
