// SPDX-License-Identifier: GPL-2.0-only
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenGoBack.Core;

[assembly: Parallelize(Workers = 4, Scope = ExecutionScope.MethodLevel)]

namespace OpenGoBack.Core.Tests;

[TestClass]
public sealed class EngineTests
{
    private string _base = "", _root = "", _data = "";
    private Repository _r = null!;

    [TestInitialize]
    public void Init()
    {
        I18n.Use("es");
        _base = Path.Combine(Path.GetTempPath(), "ogb-" + Guid.NewGuid().ToString("N"));
        _root = Path.Combine(_base, "datos");
        _data = Path.Combine(_base, "store");
        Directory.CreateDirectory(_root);
        _r = new Repository(_data);
        _r.SaveConfig(new Config { Roots = [_root], Exclusions = ["*.tmp"], MinFreePercent = 0, UseVss = false });
    }

    [TestCleanup]
    public void Clean()
    {
        _r.Dispose();
        foreach (var f in Directory.EnumerateFiles(_base, "*", SearchOption.AllDirectories))
            if (new FileInfo(f).LinkTarget == null) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_base, true);
    }

    private string P(string rel) => Path.Combine(_root, rel.Replace('/', Path.DirectorySeparatorChar));
    private void W(string rel, string text) { Directory.CreateDirectory(Path.GetDirectoryName(P(rel))!); File.WriteAllText(P(rel), text); }
    private string R(string rel) => File.ReadAllText(P(rel));
    private Snapshot Snap(string label = "") => new SnapshotEngine(_r).Create(label, "manual")!;
    private RestoreResult Restore(long id, bool mirror = true, bool safety = true, params string[] paths) =>
        new RestoreEngine(_r).Run(new() { Snapshot = id, Mirror = mirror, Safety = safety, Paths = paths });

    private void AssertClean(long id) =>
        Assert.IsEmpty(new RestoreEngine(_r).Plan(new() { Snapshot = id, Mirror = true }).Items);

    [TestMethod]
    public void FullRestoreRevertsEdits_Deletions_AndNewFiles()
    {
        W("a.txt", "uno"); W("dir/b.txt", "dos"); W("dir/ñandú 日本.txt", "tres"); W("vacio.txt", "");
        Directory.CreateDirectory(P("carpeta vacía"));
        var s = Snap();
        Assert.AreEqual(4, s.Files);
        W("a.txt", "cambiado"); File.Delete(P("dir/b.txt")); W("nuevo/x.txt", "x"); Directory.Delete(P("carpeta vacía"));
        var res = Restore(s.Id);
        Assert.IsEmpty(res.Errors);
        Assert.AreEqual("uno", R("a.txt")); Assert.AreEqual("dos", R("dir/b.txt")); Assert.AreEqual("tres", R("dir/ñandú 日本.txt"));
        Assert.AreEqual("", R("vacio.txt"));
        Assert.IsTrue(Directory.Exists(P("carpeta vacía")));
        Assert.IsFalse(Directory.Exists(P("nuevo")));
        AssertClean(s.Id);
        // El punto de seguridad permite deshacer la restauración.
        Assert.IsEmpty(Restore(res.SafetySnapshot).Errors);
        Assert.AreEqual("cambiado", R("a.txt")); Assert.AreEqual("x", R("nuevo/x.txt")); Assert.IsFalse(File.Exists(P("dir/b.txt")));
    }

    [TestMethod]
    public void WithoutMirrorNewFilesAreKept()
    {
        W("a", "1"); var s = Snap(); W("a", "22"); W("b", "nuevo");
        Restore(s.Id, mirror: false);
        Assert.AreEqual("1", R("a")); Assert.AreEqual("nuevo", R("b"));
    }

    [TestMethod]
    public void SelectiveRestoreTouchesOnlySelection()
    {
        W("a", "1"); W("d/b", "1"); W("d/c", "1"); var s = Snap();
        W("a", "22"); W("d/b", "22"); W("d/c", "22");
        Restore(s.Id, false, false, P("d/b"));
        Assert.AreEqual("22", R("a")); Assert.AreEqual("1", R("d/b")); Assert.AreEqual("22", R("d/c"));
    }

    [TestMethod]
    public void SelectiveRestoreRecreatesMissingParents()
    {
        W("x/y/z.txt", "hola"); var s = Snap(); Directory.Delete(P("x"), true);
        Assert.IsEmpty(Restore(s.Id, false, false, P("x/y/z.txt")).Errors);
        Assert.AreEqual("hola", R("x/y/z.txt"));
    }

    [TestMethod]
    public void RestoreToOtherFolderLeavesOriginals()
    {
        W("a", "1"); var s = Snap(); W("a", "22");
        var to = Path.Combine(_base, "destino");
        var res = new RestoreEngine(_r).Run(new() { Snapshot = s.Id, Target = to, Mirror = true });
        Assert.IsEmpty(res.Errors); Assert.AreEqual(0, res.SafetySnapshot);
        Assert.AreEqual("22", R("a"));
        var got = Directory.GetFiles(to, "a", SearchOption.AllDirectories);
        Assert.HasCount(1, got); Assert.AreEqual("1", File.ReadAllText(got[0]));
    }

    [TestMethod]
    public void TargetInsideStoreIsRejected()
    {
        W("a", "1"); var s = Snap();
        Assert.AreEqual("targetInside", Assert.ThrowsExactly<OgbException>(() =>
            new RestoreEngine(_r).Run(new() { Snapshot = s.Id, Target = Path.Combine(_data, "x") })).Code);
    }

    [TestMethod]
    public void SameSizeAndDateChangeIsDetectedOnRestore()
    {
        W("a", "abc"); var t = File.GetLastWriteTimeUtc(P("a")); var s = Snap();
        File.WriteAllText(P("a"), "xyz");
        if (!OperatingSystem.IsWindows()) File.SetLastWriteTimeUtc(P("a"), t); // en Linux lo delata ctime
        Restore(s.Id);
        Assert.AreEqual("abc", R("a"));
    }

    [TestMethod]
    public void ExcludedFilesAreNeitherSavedNorDeleted()
    {
        W("a", "1"); W("x.tmp", "t"); var s = Snap(); W("y.tmp", "t2"); W("nueva/z.tmp", "t3");
        Assert.AreEqual(1, s.Files);
        Restore(s.Id);
        Assert.AreEqual("t", R("x.tmp")); Assert.AreEqual("t2", R("y.tmp")); Assert.AreEqual("t3", R("nueva/z.tmp"));
    }

    [TestMethod]
    public void TypeChangesAreReverted()
    {
        W("era-archivo", "1"); W("era-carpeta/f", "2"); var s = Snap();
        File.Delete(P("era-archivo")); W("era-archivo/dentro", "x");
        Directory.Delete(P("era-carpeta"), true); W("era-carpeta", "x");
        Assert.IsEmpty(Restore(s.Id).Errors);
        Assert.AreEqual("1", R("era-archivo")); Assert.AreEqual("2", R("era-carpeta/f"));
        AssertClean(s.Id);
    }

    [TestMethod]
    public void UnchangedDataIsStoredOnce()
    {
        var big = new byte[9_000_000]; new Random(1).NextBytes(big);
        File.WriteAllBytes(P("a.bin"), big); File.WriteAllBytes(P("copia.bin"), big);
        var s1 = Snap(); Assert.IsLessThan(9_500_000L, s1.AddedBytes);
        var s2 = Snap(); Assert.AreEqual(0L, s2.AddedBytes); Assert.AreEqual(0, s2.Changes);
        big[5_000_000] ^= 1; File.WriteAllBytes(P("a.bin"), big);
        var s3 = Snap(); Assert.IsLessThan(4_300_000L, s3.AddedBytes); // solo el bloque que cambió
        Restore(s1.Id); big[5_000_000] ^= 1;
        CollectionAssert.AreEqual(big, File.ReadAllBytes(P("a.bin")));
    }

    [TestMethod]
    public void AutomaticCaptureWithoutChangesIsSkipped()
    {
        W("a", "1"); Snap();
        Assert.IsNull(new SnapshotEngine(_r).Create("", "auto", skipUnchanged: true));
        W("a", "22");
        Assert.IsNotNull(new SnapshotEngine(_r).Create("", "auto", skipUnchanged: true));
    }

    [TestMethod]
    [DataRow(0)] [DataRow(1)] [DataRow(2)]
    public void DeletingAnyPointKeepsTheOthersIntact(int which)
    {
        var ids = new long[3];
        for (int i = 0; i < 3; i++) { W("a", "v" + i + new string('x', i)); W("solo" + i, "s" + i); if (i > 0) File.Delete(P("solo" + (i - 1))); ids[i] = Snap().Id; }
        _r.Delete([ids[which]]);
        for (int i = 0; i < 3; i++)
        {
            if (i == which) continue;
            Assert.IsEmpty(Restore(ids[i], safety: false).Errors);
            Assert.AreEqual("v" + i + new string('x', i), R("a"));
            CollectionAssert.AreEqual(new[] { "a", "solo" + i }, Directory.GetFiles(_root).Select(Path.GetFileName).Order().ToArray());
        }
        // La siguiente captura parte de la referencia correcta.
        W("a", "final"); var last = Snap(); W("a", "otro"); Restore(last.Id, safety: false);
        Assert.AreEqual("final", R("a"));
        Assert.IsEmpty(_r.Verify(null, default).Damaged);
    }

    [TestMethod]
    public void RetentionRespectsPinnedAndLatest()
    {
        var ids = new List<long>();
        for (int i = 0; i < 6; i++) { W("a", new string('x', i + 1)); ids.Add(Snap().Id); }
        _r.UpdateSnapshot(ids[0], "importante", true);
        var c = _r.LoadConfig(); c.KeepLast = 2; _r.Prune(c);
        CollectionAssert.AreEqual(new[] { ids[5], ids[4], ids[0] }, _r.Snapshots().Select(s => s.Id).ToArray());
        Assert.AreEqual("pinned", Assert.ThrowsExactly<OgbException>(() => _r.Delete([ids[0]])).Code);
        c.KeepLast = 0; c.MaxStoreMb = 1; _r.Prune(c);
        Restore(ids[0]); Assert.AreEqual("x", R("a"));
    }

    [TestMethod]
    public void DamagedBlockIsReportedAndRepairedByNextCapture()
    {
        W("a", "contenido"); W("b", "sano"); var s = Snap();
        var obj = Directory.GetFiles(Path.Combine(_data, "objects"), "*", SearchOption.AllDirectories)
            .First(f => _r.Store.ReadChunk(Convert.FromHexString(Path.GetFileName(Path.GetDirectoryName(f)) + Path.GetFileName(f))).Length == 9);
        Assert.IsTrue(File.GetAttributes(obj).HasFlag(FileAttributes.ReadOnly));
        File.SetAttributes(obj, FileAttributes.Normal); File.WriteAllText(obj, "basura");
        W("a", "otra cosa"); W("b", "x");
        var res = Restore(s.Id, safety: false);
        Assert.HasCount(1, res.Errors);
        Assert.AreEqual("otra cosa", R("a"), "un bloque dañado no debe destruir el archivo actual");
        Assert.AreEqual("sano", R("b"));

        CollectionAssert.AreEqual(new[] { P("a") }, _r.Verify(null, default).AffectedFiles);
        W("a", "contenido"); Snap();
        Assert.IsEmpty(_r.Verify(null, default).Damaged);
        W("a", "z"); Assert.IsEmpty(Restore(s.Id).Errors); Assert.AreEqual("contenido", R("a"));
    }

    [TestMethod]
    public void MissingRootIsNotTreatedAsMassDeletion()
    {
        W("a", "1"); var s1 = Snap();
        Directory.Move(_root, _root + "2");
        var s2 = Snap(); Assert.AreEqual(1, s2.Skipped);
        Directory.CreateDirectory(_root);
        Restore(s2.Id, safety: false);
        Assert.AreEqual("1", R("a"));
        Assert.AreEqual(s1.Files, s2.Files);
    }

    [TestMethod]
    public void BrowseSearchHistoryAndDiff()
    {
        W("d/informe.txt", "1"); W("d/otro", "1"); var s1 = Snap();
        W("d/informe.txt", "22"); File.Delete(P("d/otro")); W("d/nuevo", "1"); var s2 = Snap();
        Assert.AreEqual(3, s2.Changes);
        Assert.AreEqual(_root, _r.ListFiles(s1.Id, "").Single().Path);
        CollectionAssert.AreEqual(new[] { "informe.txt", "otro" }, _r.ListFiles(s1.Id, P("d")).Select(f => f.Name).ToArray());
        Assert.HasCount(1, _r.Search(s2.Id, "INFORME"));
        Assert.IsEmpty(_r.Search(s2.Id, "%"));
        CollectionAssert.AreEqual(new[] { s2.Id, s1.Id }, _r.History(P("d/informe.txt")).Select(h => h.Snapshot).ToArray());
        CollectionAssert.AreEquivalent(new[] { "changed", "created", "deleted" }, _r.Diff(s1.Id, s2.Id).Select(d => d.Kind).ToArray());
    }

    [TestMethod]
    public void RecoveryMapsToAnotherRoot()
    {
        W("a", "1"); var s = Snap(); W("a", "22");
        // El "disco" del sistema aparece montado en otra ruta.
        var moved = Path.Combine(_base, "montado"); Directory.Move(_root, moved);
        var map = new PathMap().Add(_root, moved);
        var res = new RestoreEngine(_r, map).Run(new() { Snapshot = s.Id, Mirror = true });
        Assert.IsEmpty(res.Errors);
        Assert.AreEqual("1", File.ReadAllText(Path.Combine(moved, "a")));
        Assert.IsFalse(Directory.Exists(_root));
    }

    [TestMethod]
    public void OnlyOneOperationAtATime()
    {
        W("a", "1");
        using (_r.Lock()) Assert.AreEqual("busy", Assert.ThrowsExactly<OgbException>(() => Snap()).Code);
        Snap();
    }

    [TestMethod]
    public void CancelledCaptureLeavesNothingBehind()
    {
        W("a", "1");
        using var c = new CancellationTokenSource(); c.Cancel();
        Assert.ThrowsExactly<OperationCanceledException>(() => new SnapshotEngine(_r).Create("", "manual", ct: c.Token));
        Assert.IsEmpty(_r.Snapshots()); Assert.AreEqual(0L, _r.StoreBytes());
        Assert.AreEqual(1, Snap().Files);
    }

    [TestMethod]
    public void MonitorRecordsChanges()
    {
        using (var m = new ChangeMonitor(_r, _r.LoadConfig()))
        {
            W("n.txt", "1"); W("ignorar.tmp", "1"); Thread.Sleep(300);
            File.Move(P("n.txt"), P("m.txt")); Thread.Sleep(300); File.Delete(P("m.txt")); Thread.Sleep(500);
        }
        var kinds = _r.Changes("").Select(c => c.Kind).ToList();
        CollectionAssert.IsSubsetOf(new[] { "created", "renamed", "deleted" }, kinds);
        Assert.IsEmpty(_r.Changes("ignorar"));
    }

    [TestMethod]
    public void DaemonCreatesPointAndStops()
    {
        W("a", "1");
        using var stop = new CancellationTokenSource();
        var t = Task.Run(() => new Daemon(_r).Run(stop.Token));
        for (int i = 0; i < 100 && _r.Snapshots().Count == 0; i++) Thread.Sleep(100);
        Assert.IsTrue(Daemon.IsRunning(_r));
        stop.Cancel(); Assert.IsTrue(t.Wait(10000));
        Assert.AreEqual("auto", _r.Snapshots().Single().Kind);
        Assert.IsFalse(Daemon.IsRunning(_r));
    }

    [TestMethod]
    public void DaemonWaitsUntilConfigured()
    {
        W("a", "1"); File.Delete(Path.Combine(_data, "config.json"));
        using var stop = new CancellationTokenSource(1500);
        new Daemon(_r).Run(stop.Token);
        Assert.IsEmpty(_r.Snapshots());
    }

    [TestMethod]
    public void ScheduleRules()
    {
        var c = new Config { Schedule = "interval", IntervalMinutes = 60 };
        var now = new DateTime(2026, 5, 10, 14, 0, 0);
        Assert.IsTrue(Daemon.IsDue(c, now, null));
        Assert.IsFalse(Daemon.IsDue(c, now, now.AddMinutes(-59)));
        Assert.IsTrue(Daemon.IsDue(c, now, now.AddMinutes(-60)));
        Assert.IsTrue(Daemon.IsDue(c, now, now.AddDays(3)), "reloj atrasado");
        c.Schedule = "daily"; c.DailyTime = "13:00";
        Assert.IsTrue(Daemon.IsDue(c, now, now.AddHours(-2)));
        Assert.IsFalse(Daemon.IsDue(c, now, now.AddMinutes(-30)));
        Assert.IsFalse(Daemon.IsDue(c, now.AddHours(-2), now.AddHours(-20)), "ya se hizo la de ayer");
        c.Schedule = "off"; Assert.IsFalse(Daemon.IsDue(c, now, null));
    }

    [TestMethod]
    public void ConfigIsValidated()
    {
        Assert.AreEqual("notAbsolute", Assert.ThrowsExactly<OgbException>(() => new Config { Roots = ["relativa"] }.Validate()).Code);
        Assert.AreEqual("dailyTime", Assert.ThrowsExactly<OgbException>(() => new Config { DailyTime = "25:00" }.Validate()).Code);
        var c = new Config { Roots = [_root, P("dentro"), _root] }; c.Validate();
        CollectionAssert.AreEqual(new[] { _root }, c.Roots);
    }

    [TestMethod]
    public void ServeSpeaksTheProtocol()
    {
        W("a", "1");
        var input = "{\"id\":1,\"method\":\"snapshots.create\",\"params\":{\"label\":\"desde interfaz\"}}\n" +
            "no es json\n{\"id\":3,\"method\":\"nada\"}\n";
        var o = new StringWriter();
        // Se mantiene abierta la entrada hasta que responda todo.
        new Api(_data).Serve(new SlowEnd(input), o);
        var lines = o.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!).ToList();
        Assert.AreEqual("desde interfaz", (string?)lines.First(l => (long)l["id"]! == 1 && l["result"] != null)["result"]!["label"]);
        Assert.AreEqual("protocol", (string?)lines.First(l => (long)l["id"]! == 0)["error"]!["code"]);
        Assert.AreEqual("method", (string?)lines.First(l => (long)l["id"]! == 3)["error"]!["code"]);
    }

    private sealed class SlowEnd(string s) : StringReader(s)
    {
        public override string? ReadLine() { var l = base.ReadLine(); if (l == null) Thread.Sleep(2000); return l; }
    }

    [TestMethod]
    public void TranslationsAreComplete()
    {
        var es = I18n.Load("es");
        foreach (var l in I18n.Languages)
        {
            var d = I18n.Load(l);
            CollectionAssert.AreEquivalent(es.Keys, d.Keys, l);
            foreach (var (k, v) in d)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(v), l + " " + k);
                CollectionAssert.AreEquivalent(Args(es[k]), Args(v), l + " " + k);
            }
        }
        static string[] Args(string s) => Regex.Matches(s, @"\{\d\}").Select(m => m.Value).ToArray();
    }

    // ---- Linux ----

    private void LinuxOnly() { if (!OperatingSystem.IsLinux()) Assert.Inconclusive("Solo Linux"); }

    [TestMethod]
    public void LinuxMetadataAndLinksAreRestored()
    {
        LinuxOnly();
        W("s.sh", "#!/bin/sh"); File.SetUnixFileMode(P("s.sh"), (UnixFileMode)0b111_101_000);
        Directory.CreateDirectory(P("priv")); File.SetUnixFileMode(P("priv"), (UnixFileMode)0b111_000_000);
        File.CreateSymbolicLink(P("enlace"), "s.sh"); File.CreateSymbolicLink(P("roto"), "/no/existe");
        var time = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc); File.SetLastWriteTimeUtc(P("s.sh"), time);
        var s = Snap();
        File.SetUnixFileMode(P("s.sh"), (UnixFileMode)0b110_100_100); Directory.Delete(P("priv")); File.Delete(P("enlace")); File.Delete(P("roto"));
        W("enlace", "ahora archivo");
        Assert.IsEmpty(Restore(s.Id).Errors);
        Assert.AreEqual((UnixFileMode)0b111_101_000, File.GetUnixFileMode(P("s.sh")));
        Assert.AreEqual(time, File.GetLastWriteTimeUtc(P("s.sh")));
        Assert.AreEqual((UnixFileMode)0b111_000_000, File.GetUnixFileMode(P("priv")));
        Assert.AreEqual("s.sh", new FileInfo(P("enlace")).LinkTarget); Assert.AreEqual("/no/existe", new FileInfo(P("roto")).LinkTarget);
        AssertClean(s.Id);
    }

    [TestMethod]
    public void LinuxFolderSwappedForLinkIsNotWrittenThrough()
    {
        LinuxOnly();
        W("d/f", "bueno"); W("d/g", "bueno"); var s = Snap();
        var outside = Path.Combine(_base, "ajeno"); Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "f"), "ajeno");
        Directory.Delete(P("d"), true); File.CreateSymbolicLink(P("d"), outside);
        Assert.IsEmpty(Restore(s.Id).Errors);
        Assert.AreEqual("ajeno", File.ReadAllText(Path.Combine(outside, "f")));
        Assert.IsFalse(File.Exists(Path.Combine(outside, "g")));
        Assert.IsNull(new DirectoryInfo(P("d")).LinkTarget); Assert.AreEqual("bueno", R("d/f"));
    }

    [TestMethod]
    public void LostAndFoundIsNeverDeleted()
    {
        LinuxOnly();
        W("a", "1"); var s = Snap(); Directory.CreateDirectory(P("lost+found"));
        Restore(s.Id, safety: false);
        Assert.IsTrue(Directory.Exists(P("lost+found")));
    }

    [TestMethod]
    public void StoreIsPrivate()
    {
        LinuxOnly();
        Assert.AreEqual((UnixFileMode)0b111_000_000, File.GetUnixFileMode(_data));
    }

    // ---- Windows ----

    [TestMethod]
    public void WindowsAttributesAndFilesInUse()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("Solo Windows");
        W("ro.txt", "1"); File.SetAttributes(P("ro.txt"), FileAttributes.ReadOnly | FileAttributes.Hidden);
        W("enuso.txt", "1"); var s = Snap();
        File.SetAttributes(P("ro.txt"), FileAttributes.Normal); W("ro.txt", "22"); W("enuso.txt", "22");
        using (File.Open(P("enuso.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var res = Restore(s.Id, safety: false);
            Assert.AreEqual(1, res.PendingReboot + res.Errors.Length);
        }
        Assert.AreEqual("1", R("ro.txt"));
        Assert.IsTrue(File.GetAttributes(P("ro.txt")).HasFlag(FileAttributes.ReadOnly | FileAttributes.Hidden));
    }

    [TestMethod]
    public void WindowsShadowCopyReadsLockedFiles()
    {
        if (!OperatingSystem.IsWindows() || !_r.Platform.IsElevated) Assert.Inconclusive("Solo Windows con administrador");
        var c = _r.LoadConfig(); c.UseVss = true; _r.SaveConfig(c);
        W("bloqueado.dat", "secreto");
        Snapshot s;
        using (File.Open(P("bloqueado.dat"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) s = Snap();
        Assert.IsEmpty(_r.Operations().Where(o => o.Kind == "vss").Select(o => o.Detail).ToArray());
        Assert.AreEqual(0, s.Skipped);
        W("bloqueado.dat", "x"); Restore(s.Id, safety: false);
        Assert.AreEqual("secreto", R("bloqueado.dat"));
    }
}
