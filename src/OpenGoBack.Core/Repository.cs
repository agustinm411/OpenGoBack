// SPDX-License-Identifier: GPL-2.0-only
using System.Text.Json;
using OpenGoBack.Core.Platform;

namespace OpenGoBack.Core;

/// <summary>Carpeta de datos: configuración, base SQLite y almacén de bloques.</summary>
public sealed class Repository : IDisposable
{
    public string Dir { get; }
    public Sqlite Db { get; }
    public ObjectStore Store { get; }
    public IPlatform Platform { get; } = PlatformFactory.Current;

    private string ConfigFile => Path.Combine(Dir, "config.json");
    private string PendingFile => Path.Combine(Dir, "pending-restore.json");
    public string DaemonLock => Path.Combine(Dir, "daemon.lock");

    public static string DefaultDir()
    {
        if (Environment.GetEnvironmentVariable("OPENGOBACK_DATA") is { Length: > 0 } d) return d;
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(PlatformFactory.Current.IsElevated
                ? Environment.SpecialFolder.CommonApplicationData : Environment.SpecialFolder.LocalApplicationData), "OpenGoBack");
        if (PlatformFactory.Current.IsElevated) return "/var/lib/opengoback";
        var x = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        return Path.Combine(x is { Length: > 0 } ? x : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share"), "opengoback");
    }

    public Repository(string? dir = null)
    {
        Dir = Path.GetFullPath(dir ?? DefaultDir());
        if (!Directory.Exists(Dir))
        {
            Directory.CreateDirectory(Dir);
            Platform.RestrictDirectory(Dir);
        }
        var objects = Path.Combine(Dir, "objects");
        Directory.CreateDirectory(objects);
        Db = new Sqlite(Path.Combine(Dir, "opengoback.db"));
        try { Migrate(); }
        catch { Db.Dispose(); throw; }
        Store = new ObjectStore(objects, Db, Platform);
    }

    private void Migrate()
    {
        Db.Script("PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON;");
        long v = Db.Scalar("PRAGMA user_version");
        if (v > 1) throw new OgbException("newerStore");
        if (v == 1) return;
        Db.Transaction(() =>
        {
            if (Db.Scalar("PRAGMA user_version") == 1) return;
            Db.Script("""
            CREATE TABLE snapshots(
              id INTEGER PRIMARY KEY AUTOINCREMENT, created INTEGER NOT NULL, label TEXT NOT NULL, kind TEXT NOT NULL,
              pinned INTEGER NOT NULL DEFAULT 0, files INTEGER NOT NULL, total INTEGER NOT NULL, added INTEGER NOT NULL,
              changes INTEGER NOT NULL, skipped INTEGER NOT NULL, roots TEXT NOT NULL, exclusions TEXT NOT NULL);
            -- Una versión vale para toda instantánea s con from_id <= s y (to_id IS NULL o s < to_id).
            CREATE TABLE versions(
              id INTEGER PRIMARY KEY, path TEXT NOT NULL, parent TEXT NOT NULL, type TEXT NOT NULL, size INTEGER NOT NULL,
              mtime INTEGER NOT NULL, ctime INTEGER NOT NULL, mode INTEGER NOT NULL, uid INTEGER NOT NULL, gid INTEGER NOT NULL,
              link TEXT, extra TEXT, content BLOB NOT NULL, from_id INTEGER NOT NULL, to_id INTEGER);
            CREATE INDEX versions_path ON versions(path, from_id);
            CREATE INDEX versions_parent ON versions(parent, from_id);
            CREATE INDEX versions_open ON versions(to_id);
            CREATE TABLE objects(hash BLOB PRIMARY KEY, size INTEGER NOT NULL, stored INTEGER NOT NULL) WITHOUT ROWID;
            CREATE TABLE skipped(snapshot INTEGER NOT NULL REFERENCES snapshots(id) ON DELETE CASCADE, path TEXT NOT NULL, reason TEXT NOT NULL);
            CREATE INDEX skipped_snapshot ON skipped(snapshot);
            CREATE TABLE changes(id INTEGER PRIMARY KEY, utc INTEGER NOT NULL, kind TEXT NOT NULL, path TEXT NOT NULL, old TEXT);
            CREATE INDEX changes_utc ON changes(utc);
            CREATE TABLE operations(id INTEGER PRIMARY KEY, utc INTEGER NOT NULL, kind TEXT NOT NULL, detail TEXT NOT NULL, ok INTEGER NOT NULL);
            PRAGMA user_version=1;
            """);
        });
    }

    public void Dispose() => Db.Dispose();

    // ---- Configuración ----

    /// <summary>La persona ya revisó y guardó la configuración.</summary>
    public bool IsConfigured => File.Exists(ConfigFile);

    public Config LoadConfig()
    {
        if (!File.Exists(ConfigFile)) return Config.Default(Platform.IsElevated);
        try { return JsonSerializer.Deserialize(File.ReadAllText(ConfigFile), OgbJson.Default.Config) ?? throw new JsonException(); }
        catch (JsonException) { throw new OgbException("configFile", ConfigFile); }
    }

    public void SaveConfig(Config c)
    {
        c.Validate();
        WriteAtomic(ConfigFile, JsonSerializer.Serialize(c, OgbJson.Default.Config));
        Log("config", "", true);
    }

    public PendingBoot? LoadPending()
    {
        try { return File.Exists(PendingFile) ? JsonSerializer.Deserialize(File.ReadAllText(PendingFile), OgbJson.Default.PendingBoot) : null; }
        catch (JsonException) { return null; }
    }

    public void SavePending(PendingBoot? p)
    {
        if (p == null) File.Delete(PendingFile);
        else WriteAtomic(PendingFile, JsonSerializer.Serialize(p, OgbJson.Default.PendingBoot));
    }

    private static void WriteAtomic(string file, string text)
    {
        using (var f = new FileStream(file + ".tmp", FileMode.Create, FileAccess.Write))
        {
            f.Write(System.Text.Encoding.UTF8.GetBytes(text));
            f.Flush(true);
        }
        File.Move(file + ".tmp", file, true);
    }

    // ---- Bloqueos ----

    /// <summary>Solo una captura, restauración o limpieza a la vez, entre todos los procesos.</summary>
    public IDisposable Lock() => TryLock(Path.Combine(Dir, "opengoback.lock")) ?? throw new OgbException("busy");

    public static FileStream? TryLock(string file)
    {
        try { return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    // ---- Consultas ----

    private const string SnapCols = "id,created,label,kind,pinned,files,total,added,changes,skipped,roots,exclusions";

    private static Snapshot MapSnapshot(Sqlite.Row r) => new(r.Long(0), FromMs(r.Long(1)), r.Text(2), r.Text(3), r.Int(4) != 0,
        r.Long(5), r.Long(6), r.Long(7), r.Int(8), r.Int(9),
        JsonSerializer.Deserialize(r.Text(10), OgbJson.Default.StringArray)!, JsonSerializer.Deserialize(r.Text(11), OgbJson.Default.StringArray)!);

    public List<Snapshot> Snapshots() => Db.Query($"SELECT {SnapCols} FROM snapshots ORDER BY id DESC", MapSnapshot);

    public Snapshot GetSnapshot(long id) =>
        Db.Query($"SELECT {SnapCols} FROM snapshots WHERE id=?", MapSnapshot, id).FirstOrDefault() ?? throw new OgbException("noSnapshot", id);

    private const string VerCols = "id,path,type,size,mtime,ctime,mode,uid,gid,link,extra,content";

    private static Entry MapEntry(Sqlite.Row r) => new(r.Long(0), r.Text(1),
        new FileMeta(r.Text(2)[0], r.Long(3), r.Long(4), r.Long(5), r.Long(6), r.Long(7), r.Long(8), r.TextOrNull(9), r.TextOrNull(10)), r.Blob(11));

    public List<Entry> OpenEntries() => Db.Query($"SELECT {VerCols} FROM versions WHERE to_id IS NULL", MapEntry);

    public List<Entry> EntriesAt(long snapshot) =>
        Db.Query($"SELECT {VerCols} FROM versions WHERE from_id<=? AND (to_id IS NULL OR to_id>?) ORDER BY path", MapEntry, snapshot, snapshot);

    private static FileItem MapItem(Sqlite.Row r) =>
        new(r.Text(0), PathRules.Name(r.Text(0)), r.Text(1), r.Long(2), DateTime.UnixEpoch.AddTicks(r.Long(3) / 100));

    /// <summary>Contenido de una carpeta; con ruta vacía, las carpetas protegidas.</summary>
    public List<FileItem> ListFiles(long snapshot, string path)
    {
        var s = GetSnapshot(snapshot);
        const string at = "from_id<=? AND (to_id IS NULL OR to_id>?)";
        var items = path.Length == 0
            ? s.Roots.SelectMany(r => Db.Query($"SELECT path,type,size,mtime FROM versions WHERE path=? AND {at}", MapItem, r, snapshot, snapshot))
            : Db.Query($"SELECT path,type,size,mtime FROM versions WHERE parent=? AND {at}", MapItem, path, snapshot, snapshot);
        return items.OrderBy(i => i.Type == "d" ? 0 : 1).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public List<FileItem> Search(long snapshot, string text, int limit = 1000)
    {
        GetSnapshot(snapshot);
        var like = "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        return Db.Query("SELECT path,type,size,mtime FROM versions WHERE path LIKE ? ESCAPE '\\' AND from_id<=? AND (to_id IS NULL OR to_id>?) ORDER BY path",
            MapItem, like, snapshot, snapshot)
            .Where(i => i.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).Take(limit).ToList();
    }

    /// <summary>Versiones distintas de un archivo, de la más nueva a la más antigua.</summary>
    public List<FileVersion> History(string path) => Db.Query("""
        SELECT (SELECT max(s.id) FROM snapshots s WHERE s.id>=v.from_id AND (v.to_id IS NULL OR s.id<v.to_id)) sid, v.size, v.mtime
        FROM versions v WHERE v.path=? AND v.type='f' ORDER BY v.from_id DESC
        """, r => (Id: r.Long(0), Size: r.Long(1), M: r.Long(2)), path)
        .Where(x => x.Id > 0).Select(x => new FileVersion(x.Id, GetSnapshot(x.Id).CreatedUtc, x.Size, DateTime.UnixEpoch.AddTicks(x.M / 100))).ToList();

    public List<SkippedItem> Skipped(long snapshot) =>
        Db.Query("SELECT path,reason FROM skipped WHERE snapshot=? ORDER BY path", r => new SkippedItem(r.Text(0), r.Text(1)), snapshot);

    public List<DiffItem> Diff(long from, long to)
    {
        GetSnapshot(from); GetSnapshot(to);
        var a = EntriesAt(from).ToDictionary(e => e.Path, PathRules.Comparer);
        var list = new List<DiffItem>();
        foreach (var e in EntriesAt(to))
        {
            if (!a.Remove(e.Path, out var old)) list.Add(new(e.Path, "created", 0, e.Meta.Size));
            else if (old.Id != e.Id && Differs(old, e)) list.Add(new(e.Path, "changed", old.Meta.Size, e.Meta.Size));
        }
        list.AddRange(a.Values.Select(e => new DiffItem(e.Path, "deleted", e.Meta.Size, 0)));
        return list.OrderBy(d => d.Path, StringComparer.Ordinal).ToList();
    }

    private static bool Differs(Entry a, Entry b) => a.Meta.Type != b.Meta.Type || (a.Meta.Type != 'd' &&
        (a.Meta.Mode != b.Meta.Mode || a.Meta.Uid != b.Meta.Uid || a.Meta.Gid != b.Meta.Gid || a.Meta.Link != b.Meta.Link
         || a.Meta.Extra != b.Meta.Extra || !a.Content.AsSpan().SequenceEqual(b.Content)));

    public void UpdateSnapshot(long id, string label, bool pinned)
    {
        GetSnapshot(id);
        Db.Exec("UPDATE snapshots SET label=?, pinned=? WHERE id=?", label.Trim(), pinned, id);
    }

    // ---- Borrado y retención ----

    public PruneResult Delete(IReadOnlyCollection<long> ids)
    {
        using var _ = Lock();
        foreach (var id in ids) if (GetSnapshot(id).Pinned) throw new OgbException("pinned", id);
        return DeleteLocked(ids);
    }

    private PruneResult DeleteLocked(IReadOnlyCollection<long> ids)
    {
        if (ids.Count == 0) return new(0, 0);
        Db.Transaction(() =>
        {
            foreach (var id in ids) Db.Exec("DELETE FROM snapshots WHERE id=?", id);
            long max = Db.Scalar("SELECT coalesce(max(id),0) FROM snapshots");
            // La última instantánea que queda vuelve a ser la referencia para la siguiente captura.
            Db.Exec("DELETE FROM versions WHERE from_id>?", max);
            Db.Exec("UPDATE versions SET to_id=NULL WHERE to_id>?", max);
            Db.Exec("DELETE FROM versions WHERE NOT EXISTS(SELECT 1 FROM snapshots s WHERE s.id>=from_id AND (to_id IS NULL OR s.id<to_id))");
        });
        long freed = Store.Collect();
        Log("delete", string.Join(", ", ids), true);
        return new(ids.Count, freed);
    }

    /// <summary>Aplica la retención. Nunca borra las protegidas ni la más reciente.</summary>
    public PruneResult Prune(Config c)
    {
        using var _ = Lock();
        var all = Snapshots();
        var free = all.Skip(1).Where(s => !s.Pinned).ToList();
        var drop = new List<long>();
        if (c.KeepLast > 0) drop.AddRange(all.Skip(c.KeepLast).Where(s => !s.Pinned && s.Id != all[0].Id).Select(s => s.Id));
        if (c.KeepDays > 0) drop.AddRange(free.Where(s => s.CreatedUtc < DateTime.UtcNow.AddDays(-c.KeepDays)).Select(s => s.Id));
        var res = DeleteLocked(drop.Distinct().ToList());
        if (c.MaxStoreMb > 0)
            foreach (var s in free.Where(s => !drop.Contains(s.Id)).Reverse())
            {
                if (StoreBytes() <= c.MaxStoreMb * 1024 * 1024) break;
                var r = DeleteLocked([s.Id]);
                res = new(res.Snapshots + r.Snapshots, res.FreedBytes + r.FreedBytes);
            }
        return res;
    }

    public long StoreBytes() => Db.Scalar("SELECT coalesce(sum(stored),0) FROM objects");

    public VerifyResult Verify(Action<Progress>? progress, CancellationToken ct)
    {
        using var _ = Lock();
        var objs = Db.Query("SELECT hash,stored FROM objects", r => (Hash: r.Blob(0), Stored: r.Long(1)));
        var bad = new HashSet<string>();
        long n = 0;
        foreach (var (hash, _) in objs)
        {
            ct.ThrowIfCancellationRequested();
            try { Store.ReadChunk(hash); }
            catch (OgbException) { bad.Add(Convert.ToHexStringLower(hash)); }
            if (++n % 50 == 0) progress?.Invoke(new("verify", "", n, objs.Count));
        }
        int orphans = Store.SweepOrphans();
        var good = objs.Select(o => Convert.ToHexStringLower(o.Hash)).Where(h => !bad.Contains(h)).ToHashSet();
        var affected = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (path, c) in Db.Query("SELECT path,content FROM versions WHERE length(content)>0", r => (r.Text(0), r.Blob(1))))
            for (int i = 0; i < c.Length; i += ObjectStore.HashSize)
                if (Convert.ToHexStringLower(c, i, ObjectStore.HashSize) is var h && !good.Contains(h)) { bad.Add(h); affected.Add(path); }
        if (bad.Count > 0)
        {
            // Se olvida el bloque dañado para que la próxima captura lo guarde de nuevo si el archivo aún existe.
            Db.Transaction(() =>
            {
                foreach (var h in bad) Db.Exec("DELETE FROM objects WHERE hash=?", Convert.FromHexString(h));
                foreach (var p in affected) Db.Exec("UPDATE versions SET ctime=-1 WHERE path=? AND to_id IS NULL", p);
            });
        }
        Log("verify", $"{objs.Count} / {bad.Count}", bad.Count == 0);
        return new(objs.Count, objs.Sum(o => o.Stored), bad.ToArray(), orphans, affected.ToArray());
    }

    // ---- Registro ----

    public void Log(string kind, string detail, bool ok) =>
        Db.Exec("INSERT INTO operations(utc,kind,detail,ok) VALUES(?,?,?,?)", ToMs(DateTime.UtcNow), kind, detail, ok);

    public List<Operation> Operations(int limit = 500) => Db.Query("SELECT id,utc,kind,detail,ok FROM operations ORDER BY id DESC LIMIT ?",
        r => new Operation(r.Long(0), FromMs(r.Long(1)), r.Text(2), r.Text(3), r.Int(4) != 0), limit);

    public void AddChanges(IReadOnlyCollection<ChangeEvent> list)
    {
        if (list.Count == 0) return;
        Db.Transaction(() =>
        {
            using var st = Db.Prepare("INSERT INTO changes(utc,kind,path,old) VALUES(?,?,?,?)");
            foreach (var c in list) st.Run(ToMs(c.Utc), c.Kind, c.Path, c.OldPath);
        });
    }

    public List<ChangeEvent> Changes(string filter, int limit = 1000, long before = long.MaxValue) => Db.Query(
        "SELECT id,utc,kind,path,old FROM changes WHERE id<? AND (?='' OR instr(lower(path),lower(?))>0) ORDER BY id DESC LIMIT ?",
        r => new ChangeEvent(r.Long(0), FromMs(r.Long(1)), r.Text(2), r.Text(3), r.TextOrNull(4)), before, filter, filter, limit);

    public void TrimChanges(int days)
    {
        Db.Exec("DELETE FROM changes WHERE utc<?", ToMs(DateTime.UtcNow.AddDays(-days)));
        Db.Exec("DELETE FROM changes WHERE id<=(SELECT max(id) FROM changes)-500000");
        Db.Exec("DELETE FROM operations WHERE id<=(SELECT max(id) FROM operations)-10000");
    }

    public static long ToMs(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds();
    public static DateTime FromMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
}
