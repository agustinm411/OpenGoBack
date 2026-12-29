// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OpenGoBack.Core;
using static OpenGoBack.Core.I18n;

namespace OpenGoBack.Windows;

/// <summary>Muestra qué cambiará antes de restaurar y pide la confirmación.</summary>
internal static class RestoreWindow
{
    private const int Shown = 1000;

    /// <returns>true si se restauró o se programó algo.</returns>
    public static bool Open(Window owner, string title, RestoreOptions o)
    {
        bool whole = o.Paths.Length == 0;
        o.Mirror = whole;
        var plan = Dialogs.Run(owner, title, (r, p, c) => new RestoreEngine(r).Plan(o, p, c));
        if (plan == null) return false;
        if (plan.Items.Length == 0 && !whole) { Dialogs.Info(owner, T("restore.nothing")); return false; }

        var list = Dialogs.List(T("restore.plan"), ("col.action", 170), ("col.kind", 80), ("col.path", 480));
        // Cuadro de solo lectura: se puede enfocar y leer línea a línea con el lector de pantalla.
        var summary = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 12) };
        AutomationProperties.SetName(summary, title);
        var more = new TextBlock { Margin = new(0, 0, 0, 8) };
        var mirror = new CheckBox { Content = Tr.Access("restore.mirror"), IsChecked = whole, Margin = new(0, 0, 0, 4) };
        var safety = new CheckBox { Content = Tr.Access("restore.safety"), IsChecked = true, Margin = new(0, 0, 0, 12) };

        var top = new StackPanel { Children = { summary } };
        var bottom = new StackPanel { Children = { more } };
        if (o.Target == null) { bottom.Children.Add(mirror); bottom.Children.Add(safety); }
        var body = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
        body.Children.Add(top); body.Children.Add(bottom); body.Children.Add(list);
        var w = Dialogs.Frame(owner, title, body, 800, 580, out var buttons);
        w.MinHeight = 420;

        bool changed = false;
        Button now = null!;
        void Fill()
        {
            Dialogs.Fill(list, plan!.Items.Take(Shown).Select(i => new Row(i, ("col.action", T("action." + i.Action)), ("col.kind", T("type." + i.Type)), ("col.path", i.Path))), true);
            var s = plan.Items.Length == 0 ? T("restore.nothing") : T("restore.summary", plan.Create, plan.Replace, plan.Meta, plan.Delete, Size(plan.Bytes));
            if (o.Target == null && plan.Items.Any(i => IsSystem(i.Path))) s += "\n" + T("restore.systemWarn");
            summary.Text = s;
            more.Text = plan.Items.Length > Shown ? T("restore.planMore", Shown, plan.Items.Length) : "";
            now.IsEnabled = plan.Items.Length > 0;
        }
        now = Dialogs.Button("restore.now", () =>
        {
            o.Safety = safety.IsChecked == true;
            var res = Dialogs.Run(w, title, (r, p, c) => new RestoreEngine(r).Run(o, p, c));
            changed = true;
            if (res == null) return;
            w.Close();
            ShowResult(owner, res);
        });
        buttons.Children.Add(now);
        if (whole && o.Target == null && BootRecovery.Installed)
            buttons.Children.Add(Dialogs.Button("restore.boot", () =>
            {
                var ok = Dialogs.Run(w, title, (r, _, _) => { BootRecovery.Schedule(r, new PendingBoot { Snapshot = o.Snapshot, Mirror = o.Mirror, Safety = safety.IsChecked == true }); return "ok"; });
                if (ok == null) return;
                changed = true;
                w.Close();
                Dialogs.Info(owner, T("restore.bootDone", o.Snapshot));
            }));
        var cancel = Dialogs.Button("cancel", w.Close);
        cancel.IsCancel = true;
        buttons.Children.Add(cancel);
        mirror.Click += (_, _) =>
        {
            o.Mirror = mirror.IsChecked == true;
            var p2 = Dialogs.Run(w, title, (r, p, c) => new RestoreEngine(r).Plan(o, p, c));
            if (p2 != null) { plan = p2; Fill(); }
            else { o.Mirror = !o.Mirror; mirror.IsChecked = o.Mirror; }
        };
        Fill();
        w.Loaded += (_, _) => summary.Focus();
        w.ShowDialog();
        return changed;
    }

    private static bool IsSystem(string p)
    {
        var root = Path.GetPathRoot(Environment.SystemDirectory)!;
        return new[] { "Windows", "Program Files", "Program Files (x86)", "ProgramData" }.Any(d => PathRules.IsUnder(p, Path.Combine(root, d)));
    }

    private static void ShowResult(Window owner, RestoreResult r)
    {
        var s = T("restore.done", r.Restored, r.Deleted);
        if (r.PendingReboot > 0) s += "\n" + T("restore.pending", r.PendingReboot);
        if (r.SafetySnapshot > 0) s += "\n" + T("restore.safetyDone", r.SafetySnapshot);
        if (r.Errors.Length == 0) { Dialogs.Info(owner, s); return; }
        Dialogs.Error(owner, s + "\n\n" + T("restore.errors", r.Errors.Length) + "\n" + string.Join("\n", r.Errors));
    }
}
