// SPDX-License-Identifier: GPL-2.0-only
using OpenGoBack.Core.Platform;

namespace OpenGoBack.Core;

public sealed class RestoreEngine(Repository repo, PathMap? map = null)
{
    private readonly PathMap _map = map ?? PathMap.Identity;
    private readonly IPlatform _os = repo.Platform;

    private sealed class Work
    {
        public required Snapshot Snap;
        public required Func<string, string> Live;
        public readonly List<(PlanItem Item, Entry? Entry)> Items = [];
        public readonly List<Entry> Dirs = [];
    }

    public RestorePlan Plan(RestoreOptions o, Action<Progress>? progress = null, CancellationToken ct = default)
    {
        using var _ = repo.Lock();
        return ToPlan(Build(o, progress, ct));
    }

    private static RestorePlan ToPlan(Work w)
    {
        int N(string a) => w.Items.Count(i => i.Item.Action == a);
        return new(w.Snap.Id, N("create"), N("replace"), N("meta"), N("delete"),
            w.Items.Where(i => i.Item.Action is "create" or "replace").Sum(i => i.Item.Size), w.Items.Select(i => i.Item).ToArray());
    }

    private Work Build(RestoreOptions o, Action<Progress>? progress, CancellationToken ct)
    {
        var snap = repo.GetSnapshot(o.Snapshot);
        var paths = o.Paths.Select(PathRules.Normalize).ToArray();
        string? target = o.Target is { Length: > 0 } t ? PathRules.Normalize(t) : null;
        if (target != null && PathRules.IsUnder(target, repo.Dir)) throw new OgbException("targetInside");
        var w = new Work { Snap = snap, Live = target == null ? _map.Live : p => PathRules.Join(target, Relative(p)) };

        bool Wanted(string p) => paths.Length == 0 || paths.Any(x => PathRules.IsUnder(p, x));
        var all = repo.EntriesAt(snap.Id);
        var known = all.Select(e => e.Path).ToHashSet(PathRules.Comparer);
        foreach (var p in paths) if (!known.Contains(p)) throw new OgbException("notInSnapshot", p);
        var skipped = repo.Skipped(snap.Id).Select(s => s.Path).ToHashSet(PathRules.Comparer);

        // Orden por profundidad: las carpetas se crean antes que su contenido.
        long n = 0;
        var fresh = new HashSet<string>(PathRules.Comparer);
        var need = new HashSet<string>(PathRules.Comparer);
        foreach (var e in all.Where(e => Wanted(e.Path)))
            for (var p = PathRules.Parent(e.Path); p.Length > 0 && need.Add(p); p = PathRules.Parent(p)) { }
        foreach (var e in all.OrderBy(e => PathRules.Depth(e.Path)))
        {
            ct.ThrowIfCancellationRequested();
            bool wanted = Wanted(e.Path) && (paths.Length > 0 || snap.Roots.Any(r => PathRules.IsUnder(e.Path, r)));
            bool ancestor = !wanted && need.Contains(e.Path) && e.Meta.Type == 'd';
            if (!wanted && !ancestor) continue;
            if (++n % 200 == 0) progress?.Invoke(new("compare", e.Path, n, all.Count));
            // Dentro de una carpeta que se va a recrear (p. ej. hoy es un enlace) nada existe todavía.
            var live = fresh.Contains(PathRules.Parent(e.Path)) ? null : Try(() => _os.Stat(w.Live(e.Path)));
            if (e.Meta.Type == 'd' && live is not { Type: 'd' }) fresh.Add(e.Path);
            if (live == null) Add(w, "create", e);
            else if (ancestor) { /* la carpeta superior ya existe: no se toca */ continue; }
            // Lo que no se pudo leer al capturar puede ser más nuevo en el disco: no se pisa.
            else if (target == null && skipped.Contains(e.Path)) continue;
            else if (live.Type != e.Meta.Type) Add(w, "replace", e);
            else if (live.Type == 'f' && !SameContent(w.Live(e.Path), live, e, ct)) Add(w, "replace", e);
            else if (live.Type == 'l' && live.Link != e.Meta.Link) Add(w, "replace", e);
            else if (!SameMeta(live, e.Meta)) Add(w, "meta", e);
            // En otra carpeta, las superiores solo sirven de ubicación: pertenecen a quien restaura.
            if (e.Meta.Type == 'd' && !(ancestor && target != null)) w.Dirs.Add(e);
        }

        if (o.Mirror && target == null)
        {
            var scope = paths.Length > 0 ? paths.Where(p => all.Any(e => PathRules.Same(e.Path, p) && e.Meta.Type == 'd')).ToArray() : snap.Roots;
            FindExtra(w, scope, all, known, skipped, new Excluder(snap.Exclusions.Concat(repo.LoadConfig().Exclusions)), ct);
        }
        return w;
    }

    private static string Relative(string p) => p.Replace(":", "").TrimStart(PathRules.Sep);

    private static void Add(Work w, string action, Entry e) =>
        w.Items.Add((new PlanItem(action, e.Path, e.Meta.Type.ToString(), e.Meta.Size), e));

    private static T? Try<T>(Func<T?> f) where T : class
    {
        try { return f(); }
        catch (Exception e) when (SnapshotEngine.IsIo(e)) { return null; }
    }

    private bool SameContent(string livePath, FileMeta live, Entry e, CancellationToken ct)
    {
        if (live.Size != e.Meta.Size) return false;
        if (live.MtimeNs == e.Meta.MtimeNs && live.CtimeNs == e.Meta.CtimeNs) return true;
        try { using var f = _os.OpenRead(livePath); return ObjectStore.Matches(f, e.Content, ct); }
        catch (Exception x) when (SnapshotEngine.IsIo(x)) { return false; }
    }

    private static bool SameMeta(FileMeta a, FileMeta b) => a.Mode == b.Mode && a.Uid == b.Uid && a.Gid == b.Gid
        && (b.Extra == null && OperatingSystem.IsWindows() || a.Extra == b.Extra) && (b.Type == 'd' || a.MtimeNs == b.MtimeNs || (b.Type == 'l' && OperatingSystem.IsWindows()));

    /// <summary>Busca lo creado después de la instantánea, sin salir de lo que ella cubría.</summary>
    private void FindExtra(Work w, string[] scope, List<Entry> all, HashSet<string> known, HashSet<string> skipped, Excluder ex, CancellationToken ct)
    {
        var parents = all.Select(e => PathRules.Parent(e.Path)).ToHashSet(PathRules.Comparer);
        var mounts = _os.SkippedMounts();
        var found = new List<(string Path, FileMeta Meta)>();
        foreach (var root in scope)
        {
            var rm = Try(() => _os.Stat(w.Live(root)));
            if (rm is not { Type: 'd' } || skipped.Contains(root)) continue;
            var stack = new Stack<(string Path, ulong Device)>();
            stack.Push((root, rm.Device));
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var (dir, dev) = stack.Pop();
                string[] kids;
                try { kids = Directory.GetFileSystemEntries(w.Live(dir)); }
                catch (Exception e) when (SnapshotEngine.IsIo(e)) { continue; }
                foreach (var live in kids)
                {
                    var p = PathRules.Join(dir, PathRules.Name(live));
                    if (ex.Matches(p) || skipped.Contains(p) || PathRules.IsUnder(live, repo.Dir) || mounts.Contains(live)) continue;
                    var m = Try(() => _os.Stat(live));
                    if (m == null || m.Type == 'o') continue;
                    if (m.Type == 'd')
                    {
                        if (OperatingSystem.IsLinux() && PathRules.Name(p) == "lost+found") continue; // lo administra fsck
                        // Un disco montado después de la instantánea no se vacía.
                        if (m.Device != dev && !parents.Contains(p)) continue;
                        stack.Push((p, m.Device));
                    }
                    if (!known.Contains(p)) found.Add((p, m));
                }
            }
        }
        foreach (var (p, m) in found.OrderByDescending(f => PathRules.Depth(f.Path)))
            w.Items.Add((new PlanItem("delete", p, m.Type.ToString(), m.Size), null));
    }

    public RestoreResult Run(RestoreOptions o, Action<Progress>? progress = null, CancellationToken ct = default)
    {
        using var _ = repo.Lock();
        repo.GetSnapshot(o.Snapshot);
        long safety = 0;
        if (o.Safety && string.IsNullOrEmpty(o.Target))
            safety = new SnapshotEngine(repo, _map).Create(I18n.T("label.safety", o.Snapshot), "safety", progress, ct, locked: true)!.Id;

        var w = Build(o, progress, ct);
        if (_map == PathMap.Identity || o.Target != null)
        {
            var dest = o.Target ?? w.Snap.Roots.FirstOrDefault() ?? "/";
            while (!Directory.Exists(dest) && PathRules.Parent(dest) is { Length: > 0 } up) dest = up;
            var (free, total) = SnapshotEngine.Space(dest);
            if (total > 0 && w.Items.Where(i => i.Item.Action == "create").Sum(i => i.Item.Size) > free) throw new OgbException("targetSpace");
        }

        var errors = new List<string>();
        int restored = 0, deleted = 0, pending = 0;
        long n = 0;
        var broken = new HashSet<string>(PathRules.Comparer);
        // Primero los borrados: en Windows, "foo" y "Foo" son el mismo archivo.
        foreach (var (item, entry) in w.Items.OrderBy(i => i.Item.Action == "delete" ? 0 : 1))
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke(new("restore", item.Path, ++n, w.Items.Count));
            var live = w.Live(item.Path);
            // Si una carpeta no se pudo recrear, no se escribe a través de lo que haya en su lugar.
            if (broken.Count > 0 && broken.Any(b => PathRules.IsUnder(item.Path, b))) continue;
            try
            {
                switch (item.Action)
                {
                    case "delete":
                        if (item.Type == "d")
                        {
                            // Queda si contiene algo excluido o que no se pudo borrar.
                            if (Directory.EnumerateFileSystemEntries(live).Any()) continue;
                            _os.DeleteDirectory(live);
                        }
                        else _os.DeleteFile(live);
                        deleted++;
                        break;
                    case "meta":
                        if (item.Type != "d") Warn(errors, _os.Apply(live, entry!.Meta));
                        restored++;
                        break;
                    default:
                        if (WriteEntry(live, entry!, errors, ct) == ReplaceResult.PendingReboot) pending++;
                        restored++;
                        break;
                }
            }
            catch (OgbException e) { errors.Add(item.Path + ": " + e.Message); }
            catch (Exception e) when (SnapshotEngine.IsIo(e))
            {
                errors.Add(item.Path + ": " + e.Message);
                if (item.Type == "d" && item.Action != "delete") broken.Add(item.Path);
                if (SnapshotEngine.IsDiskFull(e)) break;
            }
        }
        // Permisos y fechas al final, desde las más profundas y solo en carpetas que esta restauración tocó.
        var touched = w.Items.SelectMany(i => new[] { i.Item.Path, PathRules.Parent(i.Item.Path) }).ToHashSet(PathRules.Comparer);
        bool IsDrive(string p) => OperatingSystem.IsWindows() && PathRules.Parent(p).Length == 0;
        foreach (var d in w.Dirs.Where(d => touched.Contains(d.Path) && !IsDrive(d.Path)).OrderByDescending(d => PathRules.Depth(d.Path)))
        {
            try { if (_os.Stat(w.Live(d.Path)) is { Type: 'd' }) Warn(errors, _os.Apply(w.Live(d.Path), d.Meta)); }
            catch (Exception e) when (SnapshotEngine.IsIo(e)) { errors.Add(d.Path + ": " + e.Message); }
        }
        repo.Log("restore", $"{o.Snapshot}{(o.Target == null ? "" : " -> " + o.Target)}. {I18n.T("restore.done", restored, deleted)}{(errors.Count == 0 ? "" : " " + I18n.T("restore.errors", errors.Count) + " " + errors[0])}", errors.Count == 0);
        return new(o.Snapshot, safety, restored, deleted, pending, errors.ToArray());
    }

    private static void Warn(List<string> errors, string? w) { if (w != null) errors.Add(w); }

    private ReplaceResult WriteEntry(string live, Entry e, List<string> errors, CancellationToken ct)
    {
        var parent = PathRules.Parent(live);
        if (parent.Length > 0 && !Directory.Exists(parent)) Directory.CreateDirectory(parent);
        var now = _os.Stat(live);
        if (e.Meta.Type == 'd')
        {
            if (now is { Type: 'd' }) return ReplaceResult.Done;
            if (now != null) _os.DeleteFile(live);
            Directory.CreateDirectory(live);
            return ReplaceResult.Done;
        }
        if (now is { Type: 'd' })
        {
            // Solo se vacía una carpeta si el modo espejo ya borró su contenido.
            if (Directory.EnumerateFileSystemEntries(live).Any()) throw new OgbException("notEmpty");
            _os.DeleteDirectory(live);
        }
        var tmp = PathRules.Join(parent, $".ogb-{Guid.NewGuid():N}.tmp");
        try
        {
            if (e.Meta.Type == 'l') _os.CreateLink(tmp, e.Meta);
            else
                using (var f = _os.CreateTemp(tmp))
                {
                    repo.Store.CopyTo(e.Content, f, ct);
                    ((FileStream)f).Flush(true);
                }
            Warn(errors, _os.Apply(tmp, e.Meta));
            if (e.Meta.Type == 'l' && now != null && OperatingSystem.IsWindows()) _os.DeleteFile(live);
            return _os.Replace(tmp, live);
        }
        catch
        {
            try { if (_os.Stat(tmp) != null) _os.DeleteFile(tmp); }
            catch (Exception x) when (SnapshotEngine.IsIo(x)) { /* el error original es el que importa */ }
            throw;
        }
    }
}
