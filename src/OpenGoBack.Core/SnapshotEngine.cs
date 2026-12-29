// SPDX-License-Identifier: GPL-2.0-only
using System.Text.Json;
using OpenGoBack.Core.Platform;

namespace OpenGoBack.Core;

public sealed class SnapshotEngine(Repository repo, PathMap? map = null)
{
    private readonly PathMap _map = map ?? PathMap.Identity;
    private readonly IPlatform _os = repo.Platform;

    private sealed class Scan
    {
        public required Dictionary<string, Entry> Open;
        public required Excluder Excluder;
        public required PathMap Read;
        public required IReadOnlySet<string> Mounts;
        public required CancellationToken Ct;
        public Action<Progress>? Progress;
        public readonly List<Entry> New = [];
        public readonly List<(long Id, long Ctime)> Touch = [];
        public readonly List<long> Close = [];
        public readonly HashSet<string> Seen = new(PathRules.Comparer);
        public readonly List<SkippedItem> Skipped = [];
        public readonly HashSet<string> Unread = new(PathRules.Comparer);
        public long Files, Bytes, Added, SinceSpaceCheck;
        public int MinFree, Deleted;
        public DateTime LastReport;
    }

    /// <summary>
    /// Captura el estado actual. Devuelve null si skipUnchanged y no hubo cambios.
    /// El llamador puede tener ya el bloqueo del repositorio (locked).
    /// </summary>
    public Snapshot? Create(string label, string kind, Action<Progress>? progress = null, CancellationToken ct = default,
        bool skipUnchanged = false, bool locked = false, bool allowShadow = true)
    {
        var cfg = repo.LoadConfig();
        cfg.Validate();
        if (cfg.Roots.Length == 0) throw new OgbException("noRoots");
        using var hold = locked ? null : repo.Lock();

        var shadows = new List<IDisposable>();
        try
        {
            CheckSpace(cfg.MinFreePercent);
            var scan = new Scan
            {
                Open = repo.OpenEntries().ToDictionary(e => e.Path, PathRules.Comparer),
                Excluder = new Excluder(cfg.Exclusions),
                Read = _map, Mounts = _os.SkippedMounts(), Ct = ct, Progress = progress, MinFree = cfg.MinFreePercent,
            };
            if (OperatingSystem.IsWindows() && cfg.UseVss && allowShadow && _os.IsElevated && _map == PathMap.Identity)
                scan.Read = Shadows(cfg.Roots, shadows, scan);

            foreach (var root in cfg.Roots) ScanRoot(root, scan);

            foreach (var e in scan.Open.Values)
            {
                if (scan.Seen.Contains(e.Path)) continue;
                // Lo que no se pudo leer conserva su última versión conocida.
                if (UnderAny(e.Path, scan.Unread)) { if (e.Meta.Type == 'f') { scan.Files++; scan.Bytes += e.Meta.Size; } continue; }
                scan.Close.Add(e.Id);
                scan.Deleted++;
            }

            int changes = scan.New.Count(e => e.Meta.Type != 'd') + scan.Deleted;
            if (skipUnchanged && scan.New.Count == 0 && scan.Close.Count == 0 && repo.Db.Scalar("SELECT count(*) FROM snapshots") > 0)
            {
                repo.Store.CommitPending(); // bloques dañados que se volvieron a guardar
                repo.Store.ClearPending();
                return null;
            }
            progress?.Invoke(new("commit", "", scan.Files, scan.Files));
            if (OperatingSystem.IsLinux()) _os.Flush(repo.Dir);
            return Commit(label.Trim(), kind, cfg, scan, changes);
        }
        catch
        {
            repo.Store.DiscardPending();
            throw;
        }
        finally { foreach (var s in shadows) s.Dispose(); }
    }

    private Snapshot Commit(string label, string kind, Config cfg, Scan s, int changes)
    {
        long id = 0;
        repo.Db.Transaction(() =>
        {
            repo.Db.Exec("INSERT INTO snapshots(created,label,kind,files,total,added,changes,skipped,roots,exclusions) VALUES(?,?,?,?,?,?,?,?,?,?)",
                Repository.ToMs(DateTime.UtcNow), label, kind, s.Files, s.Bytes, s.Added, changes, s.Skipped.Count,
                JsonSerializer.Serialize(cfg.Roots, OgbJson.Default.StringArray), JsonSerializer.Serialize(cfg.Exclusions, OgbJson.Default.StringArray));
            id = repo.Db.Scalar("SELECT last_insert_rowid()");
            repo.Store.CommitPending();
            using var close = repo.Db.Prepare("UPDATE versions SET to_id=? WHERE id=?");
            foreach (var c in s.Close) close.Run(id, c);
            using var touch = repo.Db.Prepare("UPDATE versions SET ctime=? WHERE id=?");
            foreach (var (vid, ctime) in s.Touch) touch.Run(ctime, vid);
            using var add = repo.Db.Prepare("INSERT INTO versions(path,parent,type,size,mtime,ctime,mode,uid,gid,link,extra,content,from_id) VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?)");
            foreach (var e in s.New)
                add.Run(e.Path, PathRules.Parent(e.Path), e.Meta.Type.ToString(), e.Meta.Size, e.Meta.MtimeNs, e.Meta.CtimeNs, e.Meta.Mode,
                    e.Meta.Uid, e.Meta.Gid, e.Meta.Link, e.Meta.Extra, e.Content, id);
            using var skip = repo.Db.Prepare("INSERT INTO skipped(snapshot,path,reason) VALUES(?,?,?)");
            foreach (var k in s.Skipped) skip.Run(id, k.Path, k.Reason);
        });
        repo.Store.ClearPending();
        repo.Log("snapshot", $"{id} {label}".Trim(), true);
        return repo.GetSnapshot(id);
    }

    private PathMap Shadows(string[] roots, List<IDisposable> shadows, Scan scan)
    {
        var m = new PathMap();
        if (!OperatingSystem.IsWindows()) return m;
        foreach (var drive in roots.Select(r => Path.GetPathRoot(r)!.ToUpperInvariant()).Distinct())
        {
            if (drive.Length != 3 || new DriveInfo(drive) is not { DriveType: DriveType.Fixed }) continue;
            try
            {
                scan.Progress?.Invoke(new("shadow", drive, 0, 0));
                var s = VolumeShadow.Create(drive);
                shadows.Add(s);
                m.Add(drive, s.DevicePath);
            }
            catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception)
            {
                repo.Log("vss", drive + " " + e.Message, false); // se sigue leyendo el volumen directamente
            }
        }
        return m;
    }

    /// <summary>Windows no entrega atributos de la raíz de una copia VSS: se leen de la unidad real.</summary>
    private FileMeta? StatRoot(string path, Scan s) =>
        _os.Stat(OperatingSystem.IsWindows() && PathRules.Parent(path).Length == 0 ? _map.Live(path) : s.Read.Live(path));

    private void ScanRoot(string root, Scan s)
    {
        FileMeta? meta;
        try { meta = StatRoot(root, s); }
        catch (Exception e) when (IsIo(e)) { Skip(s, root, e.Message); return; }
        // Una raíz ausente suele ser un disco sin montar: no se interpreta como borrado masivo.
        if (meta == null) { Skip(s, root, I18n.T("skip.missing")); return; }
        // Las carpetas superiores de la raíz se guardan para poder recrearlas con sus permisos.
        for (var p = PathRules.Parent(root); p.Length > 0 && !s.Seen.Contains(p); p = PathRules.Parent(p))
            if (StatRoot(p, s) is { Type: 'd' } pm) Record(p, pm, s);

        var stack = new Stack<(string Path, FileMeta Meta)>();
        stack.Push((root, meta));
        while (stack.Count > 0)
        {
            s.Ct.ThrowIfCancellationRequested();
            var (path, m) = stack.Pop();
            Record(path, m, s);
            if (m.Type != 'd') continue;
            string[] children;
            try { children = Directory.GetFileSystemEntries(s.Read.Live(path)); }
            catch (Exception e) when (IsIo(e)) { Skip(s, path, e.Message); continue; }
            foreach (var live in children)
            {
                var child = PathRules.Join(path, PathRules.Name(live));
                if (s.Excluder.Matches(child) || PathRules.IsUnder(_map.Live(child), repo.Dir)) continue;
                if (s.Mounts.Contains(_map.Live(child))) { Skip(s, child, I18n.T("skip.mount")); continue; }
                try
                {
                    var cm = _os.Stat(live);
                    if (cm == null) { if (live.Contains('\uFFFD')) Skip(s, child, I18n.T("skip.name")); continue; }
                    if (cm.Type == 'o') { if (OperatingSystem.IsWindows()) Skip(s, child, I18n.T("skip.cloud")); continue; }
                    stack.Push((child, cm));
                }
                catch (Exception e) when (IsIo(e)) { Skip(s, child, e.Message); }
            }
        }
    }

    private void Record(string path, FileMeta m, Scan s)
    {
        if (!s.Seen.Add(path)) return;
        Report(s, path);
        s.Open.TryGetValue(path, out var old);
        if (old != null && old.Meta.Type != m.Type) { s.Close.Add(old.Id); old = null; }

        byte[] content = [];
        if (m.Type == 'f')
        {
            bool sameStat = old != null && old.Meta.Size == m.Size && old.Meta.MtimeNs == m.MtimeNs && old.Meta.CtimeNs == m.CtimeNs;
            if (sameStat) content = old!.Content;
            else
            {
                try
                {
                    for (int attempt = 0; ; attempt++)
                    {
                        long added;
                        using (var f = _os.OpenRead(s.Read.Live(path))) (content, added) = repo.Store.Put(f, s.Ct);
                        s.Added += added;
                        s.SinceSpaceCheck += added;
                        var after = _os.Stat(s.Read.Live(path));
                        if (after == null || (after.Size == m.Size && after.MtimeNs == m.MtimeNs)) break;
                        m = after;
                        if (attempt == 1) { s.Skipped.Add(new(path, I18n.T("skip.changing"))); break; }
                    }
                }
                catch (Exception e) when (IsIo(e))
                {
                    if (IsDiskFull(e)) throw new OgbException("space", 0);
                    s.Seen.Remove(path);
                    Skip(s, path, e.Message);
                    return;
                }
                if (s.SinceSpaceCheck > 256L * 1024 * 1024) { s.SinceSpaceCheck = 0; CheckSpace(s.MinFree); }
            }
            s.Files++;
            s.Bytes += m.Size;
        }

        if (old != null)
        {
            var a = old.Meta;
            // La fecha de una carpeta cambia con su contenido: no cuenta como versión nueva.
            if (a.Mode == m.Mode && a.Uid == m.Uid && a.Gid == m.Gid && a.Link == m.Link && a.Extra == m.Extra
                && (m.Type == 'd' || (a.MtimeNs == m.MtimeNs && old.Content.AsSpan().SequenceEqual(content))))
            {
                if (a.CtimeNs != m.CtimeNs && m.Type == 'f') s.Touch.Add((old.Id, m.CtimeNs));
                return;
            }
            s.Close.Add(old.Id);
        }
        s.New.Add(new Entry(0, path, m, content));
    }

    /// <summary>Anota la omisión; la ruta y su contenido conservan su versión anterior.</summary>
    private static void Skip(Scan s, string path, string reason)
    {
        s.Skipped.Add(new(path, reason));
        s.Unread.Add(path);
    }

    private static bool UnderAny(string path, HashSet<string> set)
    {
        if (set.Count == 0) return false;
        for (var p = path; p.Length > 0; p = PathRules.Parent(p)) if (set.Contains(p)) return true;
        return false;
    }

    private static void Report(Scan s, string path)
    {
        if (s.Progress == null || (DateTime.UtcNow - s.LastReport).TotalMilliseconds < 150) return;
        s.LastReport = DateTime.UtcNow;
        s.Progress(new("scan", path, s.Files, 0));
    }

    private void CheckSpace(int minPercent)
    {
        var (free, total) = Space(repo.Dir);
        if (total > 0 && free * 100 / total < minPercent) throw new OgbException("space", minPercent);
    }

    public static (long Free, long Total) Space(string dir)
    {
        try { var d = new DriveInfo(dir); return (d.AvailableFreeSpace, d.TotalSize); }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return (0, 0); }
    }

    internal static bool IsDiskFull(Exception e) => e is IOException && (e.HResult & 0xFFFF) is 28 or 39 or 112;
    internal static bool IsIo(Exception e) => e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
}
