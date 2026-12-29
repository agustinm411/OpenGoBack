// SPDX-License-Identifier: GPL-2.0-only
using OpenGoBack.Core;
using static OpenGoBack.Core.I18n;

namespace OpenGoBack.Cli;

/// <summary>
/// Recuperación con el sistema detenido. En Linux, root es donde se montó el sistema (/root en initramfs).
/// En Windows, es la unidad que hoy tiene el sistema y que normalmente es C: (por ejemplo, D:\).
/// </summary>
internal static class Recovery
{
    public static int Run(string root, string? data, string? lang)
    {
        root = Path.GetFullPath(root);
        data ??= Path.Combine(root, OperatingSystem.IsWindows() ? @"ProgramData\OpenGoBack" : "var/lib/opengoback");
        if (!File.Exists(Path.Combine(data, "opengoback.db"))) { Console.WriteLine(T("rec.none", data)); return 3; }
        var map = OperatingSystem.IsWindows() ? new PathMap().Add(@"C:\", root) : new PathMap().Add("/", root);

        using var r = new Repository(data);
        try { I18n.Use(lang ?? r.LoadConfig().Language); }
        catch (OgbException e) { Console.WriteLine(e.Message); }

        Console.WriteLine();
        Console.WriteLine(T("rec.title"));
        var pending = r.LoadPending();
        if (pending != null)
        {
            r.SavePending(null); // se intenta una sola vez, aunque falle
            Console.WriteLine(T("rec.auto", pending.Snapshot));
            return Restore(r, map, pending.Snapshot, pending.Mirror, pending.Safety) ? 0 : 1;
        }

        var points = r.Snapshots();
        if (points.Count == 0) { Console.WriteLine(T("rec.none", data)); return 3; }
        foreach (var s in points) Console.WriteLine(Program.PointLine(s));
        while (true)
        {
            Console.WriteLine(T("rec.choose"));
            var text = Console.ReadLine()?.Trim();
            if (string.IsNullOrEmpty(text)) { Console.WriteLine(T("rec.unchanged")); return 0; }
            if (!long.TryParse(text, out var id) || points.All(p => p.Id != id)) { Console.WriteLine(T("rec.badNumber")); continue; }
            try
            {
                Program.PrintPlan(new RestoreEngine(r, map).Plan(new RestoreOptions { Snapshot = id, Mirror = true }), 40);
            }
            catch (OgbException e) { Console.WriteLine(e.Message); continue; }
            var word = T("yes").ToUpperInvariant();
            Console.WriteLine(T("rec.confirm", word));
            var answer = Console.ReadLine()?.Trim() ?? "";
            // Sin tildes también vale: el teclado puede no tener la distribución habitual.
            if (!answer.Equals(word, StringComparison.OrdinalIgnoreCase) && !answer.Equals(word.Replace('Í', 'I'), StringComparison.OrdinalIgnoreCase)) continue;
            return Restore(r, map, id, true, true) ? 0 : 1;
        }
    }

    private static bool Restore(Repository r, PathMap map, long id, bool mirror, bool safety)
    {
        var opt = new RestoreOptions { Snapshot = id, Mirror = mirror, Safety = safety };
        var last = DateTime.UtcNow;
        void Show(Progress p)
        {
            if ((DateTime.UtcNow - last).TotalSeconds < 5) return;
            last = DateTime.UtcNow;
            Console.WriteLine(T("phase." + p.Phase) + (p.Total > 0 ? $" {p.Done * 100 / p.Total} %" : $" {p.Done}"));
        }
        try
        {
            RestoreResult res;
            try { res = new RestoreEngine(r, map).Run(opt, Show); }
            catch (OgbException e) when (e.Code == "space")
            {
                // Con el disco lleno no se puede crear el punto de seguridad, pero restaurar sigue siendo posible.
                Console.WriteLine(e.Message);
                opt.Safety = false;
                res = new RestoreEngine(r, map).Run(opt, Show);
            }
            Program.PrintResult(res);
            return res.Errors.Length == 0;
        }
        catch (Exception e) when (e is OgbException or SqliteException or IOException or UnauthorizedAccessException)
        {
            Console.WriteLine(e.Message);
            r.Log("restore", e.Message, false);
            return false;
        }
    }
}
