// SPDX-License-Identifier: GPL-2.0-only
using System.Collections.Concurrent;
using System.Globalization;

namespace OpenGoBack.Core;

/// <summary>Registra cambios en las carpetas protegidas, en tiempo real.</summary>
public sealed class ChangeMonitor : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly ConcurrentQueue<ChangeEvent> _queue = new();
    private readonly Repository _repo;
    private readonly Excluder _excluder;

    public ChangeMonitor(Repository repo, Config c)
    {
        _repo = repo;
        _excluder = new Excluder(c.Exclusions);
        foreach (var root in c.Roots.Where(Directory.Exists))
        {
            try
            {
                var w = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true, InternalBufferSize = 65536,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.Security,
                };
                w.Created += (_, e) => Add("created", e.FullPath);
                w.Changed += (_, e) => Add("changed", e.FullPath);
                w.Deleted += (_, e) => Add("deleted", e.FullPath);
                w.Renamed += (_, e) => Add("renamed", e.FullPath, e.OldFullPath);
                w.Error += (_, e) => _repo.Log("monitor", root + ": " + e.GetException().Message, false);
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception e) when (SnapshotEngine.IsIo(e)) { repo.Log("monitor", root + ": " + e.Message, false); }
        }
    }

    private void Add(string kind, string path, string? old = null)
    {
        if (PathRules.IsUnder(path, _repo.Dir) || _excluder.MatchesTree(path) || PathRules.Name(path).StartsWith(".ogb-")) return;
        if (_queue.Count < 100_000) _queue.Enqueue(new ChangeEvent(0, DateTime.UtcNow, kind, path, old));
    }

    /// <summary>Guarda lo pendiente; varias modificaciones seguidas del mismo archivo cuentan como una.</summary>
    public void Flush()
    {
        var list = new List<ChangeEvent>();
        var seen = new HashSet<string>(PathRules.Comparer);
        for (int n = _queue.Count; n > 0 && _queue.TryDequeue(out var e); n--)
        {
            if (e.Kind == "changed") { if (!seen.Add(e.Path) || Directory.Exists(e.Path)) continue; }
            else if (e.Kind == "created") seen.Add(e.Path);
            else seen.Remove(e.Path);
            list.Add(e);
        }
        _repo.AddChanges(list);
    }

    public void Dispose()
    {
        foreach (var w in _watchers) w.Dispose();
        Flush();
    }
}

/// <summary>Servicio en segundo plano: programación, retención y registro de cambios.</summary>
public sealed class Daemon(Repository repo)
{
    public static bool IsRunning(Repository r)
    {
        if (!File.Exists(r.DaemonLock)) return false;
        using var l = Repository.TryLock(r.DaemonLock);
        return l == null;
    }

    public static bool IsDue(Config c, DateTime nowLocal, DateTime? lastAttemptLocal)
    {
        switch (c.Schedule)
        {
            case "interval":
                // Un reloj atrasado no debe detener las capturas.
                return lastAttemptLocal == null || nowLocal - lastAttemptLocal >= TimeSpan.FromMinutes(c.IntervalMinutes) || lastAttemptLocal > nowLocal.AddMinutes(5);
            case "daily":
                var at = nowLocal.Date + TimeOnly.ParseExact(c.DailyTime, "HH:mm", CultureInfo.InvariantCulture).ToTimeSpan();
                if (nowLocal < at) at = at.AddDays(-1);
                return lastAttemptLocal == null || lastAttemptLocal < at || lastAttemptLocal > nowLocal.AddMinutes(5);
            default:
                return false;
        }
    }

    public void Run(CancellationToken stop, Action<string>? log = null)
    {
        using var me = Repository.TryLock(repo.DaemonLock) ?? throw new OgbException("daemonRunning");
        var stampFile = Path.Combine(repo.Dir, "last-run");
        DateTime? last = File.Exists(stampFile) ? File.GetLastWriteTime(stampFile) : null;
        bool starting = true;
        ChangeMonitor? monitor = null;
        string loaded = "";
        var trim = DateTime.MinValue;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    // Recién instalado no copia nada: la primera captura puede ocupar mucho espacio y la decide la persona.
                    if (!repo.IsConfigured) { stop.WaitHandle.WaitOne(TimeSpan.FromSeconds(5)); continue; }
                    var c = repo.LoadConfig();
                    var key = c.Monitor + "|" + string.Join('|', c.Roots) + "|" + string.Join('|', c.Exclusions);
                    if (key != loaded)
                    {
                        monitor?.Dispose();
                        monitor = c.Monitor ? new ChangeMonitor(repo, c) : null;
                        loaded = key;
                    }
                    monitor?.Flush();
                    if (DateTime.UtcNow - trim > TimeSpan.FromHours(1)) { repo.TrimChanges(c.ChangeDays); trim = DateTime.UtcNow; }

                    if ((starting && c.SnapshotOnStart && c.Schedule != "off") || IsDue(c, DateTime.Now, last))
                    {
                        // El intento cuenta aunque falle, para no repetir sin pausa.
                        File.WriteAllText(stampFile, "");
                        last = DateTime.Now;
                        var s = new SnapshotEngine(repo).Create(I18n.T("label.auto"), "auto", ct: stop, skipUnchanged: true);
                        log?.Invoke(s == null ? I18n.T("daemon.unchanged") : I18n.T("daemon.created", s.Id, s.Changes));
                        repo.Prune(c);
                    }
                    starting = false;
                }
                catch (OperationCanceledException) { break; }
                catch (Exception e) when (e is OgbException or SqliteException || SnapshotEngine.IsIo(e))
                {
                    log?.Invoke(e.Message);
                    try { repo.Log("auto", e.Message, false); } catch (SqliteException) { /* disco lleno o base ocupada */ }
                }
                stop.WaitHandle.WaitOne(TimeSpan.FromSeconds(2));
            }
        }
        finally { monitor?.Dispose(); }
    }
}
