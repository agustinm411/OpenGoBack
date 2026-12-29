// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using OpenGoBack.Core;
using static OpenGoBack.Core.I18n;

namespace OpenGoBack.Windows;

public partial class MainWindow : Window
{
    private static readonly string[] Modes = ["off", "interval", "daily"], Langs = ["auto", "es", "en", "pt"];
    private readonly ListView _points, _files, _changes, _ops;
    private List<Snapshot> _snaps = [];
    private Status? _status;
    private string _path = "";
    private bool _filling;

    public MainWindow()
    {
        InitializeComponent();
        PointsHost.Content = _points = Dialogs.List(T("tab.points"), ("col.date", 140), ("col.label", 260), ("col.kind", 100), ("col.changes", 80),
            ("col.files", 80), ("col.size", 90), ("col.pinned", 90), ("col.id", 80));
        FilesHost.Content = _files = Dialogs.List(T("tab.files"), ("col.name", 260), ("col.kind", 80), ("col.size", 90), ("col.modified", 140), ("col.path", 360));
        ChangesHost.Content = _changes = Dialogs.List(T("log.changes"), ("col.date", 140), ("col.action", 110), ("col.path", 640));
        OpsHost.Content = _ops = Dialogs.List(T("log.operations"), ("col.date", 140), ("col.action", 230), ("col.result", 120), ("col.detail", 420));
        _points.SelectionMode = _changes.SelectionMode = _ops.SelectionMode = SelectionMode.Single;
        _points.KeyDown += (_, e) => { if (e.Key == Key.Enter) OnBrowse(this, e); else if (e.Key == Key.Delete) OnDelete(this, e); };
        _points.MouseDoubleClick += (_, e) => { if (_points.SelectedItem != null) OnBrowse(this, e); };
        _files.KeyDown += (_, e) => { if (e.Key == Key.Enter) OnOpen(); else if (e.Key == Key.Back) OnUp(this, e); };
        _files.MouseDoubleClick += (_, _) => { if (_files.SelectedItem != null) OnOpen(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F5) OnRefresh(this, e);
            else if (e.Key == Key.F1) OnManual(this, e);
            else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) OnCreate(this, e);
            else return;
            e.Handled = true;
        };
        Loaded += (_, _) =>
        {
            Reload();
            if (Dialogs.Run(this, T("tab.settings"), (r, _, _) => r.LoadConfig()) is { } c) ShowConfig(c);
            if (_points.Items.Count > 0) Dialogs.FocusRow(_points); else _points.Focus();
        };
    }

    private static T? Get<T>(ListView l) where T : class => (l.SelectedItem as Row)?.Data as T;

    private void Say(string text) { Bar.Text = text; Dialogs.Announce(Bar); }

    // ---- Puntos ----

    private void Reload()
    {
        var x = Dialogs.Run(this, T("loading"), (r, _, _) => Tuple.Create(Api.GetStatus(r), r.Snapshots()));
        if (x == null) return;
        (_status, _snaps) = x;
        var s = _snaps.Count == 0 ? T("status.empty") : T("status.summary", _snaps.Count, Date(_status.LastSnapshotUtc!.Value), Size(_status.StoreBytes), Size(_status.FreeBytes));
        s += "\n" + T(_status.DaemonRunning ? "status.daemonOn" : "status.daemonOff");
        if (_status.PendingBootRestore > 0) s += "\n" + T("status.pending", _status.PendingBootRestore);
        Summary.Text = s;
        PointButtons.IsEnabled = _snaps.Count > 0;
        Dialogs.Fill(_points, _snaps.Select(p => new Row(p, ("col.date", Date(p.CreatedUtc)), ("col.label", p.Label), ("col.kind", T("kind." + p.Kind)),
            ("col.changes", p.Changes.ToString()), ("col.files", p.Files.ToString()), ("col.size", Size(p.TotalBytes)), ("col.pinned", T(p.Pinned ? "yes" : "no")), ("col.id", p.Id.ToString()))));

        long keep = (PointBox.SelectedItem as ComboBoxItem)?.Tag as long? ?? 0;
        _filling = true;
        PointBox.Items.Clear();
        foreach (var p in _snaps) PointBox.Items.Add(new ComboBoxItem { Content = $"{p.Id}. {Date(p.CreatedUtc)}. {p.Label}", Tag = p.Id });
        SelectPoint(keep);
        _filling = false;
        LoadFolder(_path);
    }

    private void SelectPoint(long id)
    {
        int i = _snaps.FindIndex(p => p.Id == id);
        PointBox.SelectedIndex = i >= 0 ? i : _snaps.Count > 0 ? 0 : -1;
    }

    private void OnRefresh(object s, RoutedEventArgs e) { Reload(); if (Tabs.SelectedIndex == 2) LoadLog(); }

    private void OnCreate(object s, RoutedEventArgs e)
    {
        if (Dialogs.Edit(this, Tr.PlainText("points.create"), "", null) is not { } d) return;
        var x = Dialogs.Run(this, Tr.PlainText("points.create"), (r, p, c) =>
        {
            var n = new SnapshotEngine(r).Create(d.Label, "manual", p, c)!;
            return Tuple.Create(n, r.Skipped(n.Id));
        });
        if (x == null) return;
        _points.SelectedIndex = -1;
        Reload();
        var text = T("points.created", x.Item1.Id, x.Item1.Files, x.Item1.Changes);
        if (x.Item2.Count > 0) text += "\n\n" + T("points.skipped", x.Item2.Count) + "\n" + string.Join("\n", x.Item2.Select(k => k.Path + ": " + k.Reason));
        Dialogs.Info(this, text);
        Dialogs.FocusRow(_points);
    }

    private void OnRestorePoint(object s, RoutedEventArgs e)
    {
        if (Get<Snapshot>(_points) is { } p && RestoreWindow.Open(this, T("restore.title", p.Id, Date(p.CreatedUtc)), new RestoreOptions { Snapshot = p.Id })) Reload();
    }

    private void OnBrowse(object s, RoutedEventArgs e)
    {
        if (Get<Snapshot>(_points) is not { } p) return;
        _filling = true; SelectPoint(p.Id); _filling = false;
        Tabs.SelectedIndex = 1;
        LoadFolder("");
        Dispatcher.BeginInvoke(() => Dialogs.FocusRow(_files), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void OnCompare(object s, RoutedEventArgs e)
    {
        int i = _points.SelectedIndex;
        if (i < 0) return;
        if (i + 1 >= _snaps.Count) { Dialogs.Info(this, T("points.first")); return; }
        long to = _snaps[i].Id, from = _snaps[i + 1].Id;
        var d = Dialogs.Run(this, Tr.PlainText("points.compare"), (r, _, _) => r.Diff(from, to));
        if (d == null) return;
        if (d.Count == 0) { Dialogs.Info(this, T("points.noDiff")); return; }
        var title = T("points.diffTitle", from, to);
        var list = Dialogs.List(title, ("col.action", 120), ("col.path", 500), ("col.size", 90));
        Dialogs.Fill(list, d.Select(x => new Row(x, ("col.action", T("change." + x.Kind)), ("col.path", x.Path), ("col.size", Size(x.NewSize)))));
        var w = Dialogs.Frame(this, title, list, 780, 500, out var b);
        var close = Dialogs.Button("close", w.Close); close.IsCancel = true; b.Children.Add(close);
        w.Loaded += (_, _) => Dialogs.FocusRow(list);
        w.ShowDialog();
    }

    private void OnEdit(object s, RoutedEventArgs e)
    {
        if (Get<Snapshot>(_points) is not { } p || Dialogs.Edit(this, Tr.PlainText("points.edit"), p.Label, p.Pinned) is not { } d) return;
        if (Dialogs.Run(this, Tr.PlainText("points.edit"), (r, _, _) => { r.UpdateSnapshot(p.Id, d.Label, d.Pinned); return "ok"; }) != null) Reload();
        Dialogs.FocusRow(_points);
    }

    private void OnDelete(object s, RoutedEventArgs e)
    {
        if (Get<Snapshot>(_points) is not { } p || !Dialogs.Ask(this, T("points.deleteAsk", p.Id, Date(p.CreatedUtc)))) return;
        var x = Dialogs.Run(this, Tr.PlainText("points.delete"), (r, _, _) => r.Delete([p.Id]));
        if (x == null) return;
        Reload();
        Dialogs.FocusRow(_points);
        Say(T("points.deleted", x.Snapshots, Size(x.FreedBytes)));
    }

    // ---- Archivos ----

    private long Point => (PointBox.SelectedItem as ComboBoxItem)?.Tag as long? ?? 0;

    private void LoadFolder(string path)
    {
        if (Point == 0) { _files.ItemsSource = null; return; }
        long id = Point;
        var l = Dialogs.Run(this, T("loading"), (r, _, _) => r.ListFiles(id, path));
        if (l == null) return;
        bool same = path == _path;
        _path = path;
        Folder.Text = path.Length == 0 ? T("files.roots") : path;
        Up.IsEnabled = path.Length > 0;
        ShowFiles(l, !same);
        Say(Folder.Text + ". " + T("files.items", l.Count));
    }

    private void ShowFiles(List<FileItem> l, bool reset) => Dialogs.Fill(_files, l.Select(f => new Row(f, ("col.name", f.Name), ("col.kind", T("type." + f.Type)),
        ("col.size", f.Type == "f" ? Size(f.Size) : ""), ("col.modified", Date(f.ModifiedUtc)), ("col.path", f.Path))), reset);

    private void OnPointChosen(object s, SelectionChangedEventArgs e) { if (!_filling) LoadFolder(_path); }

    private void OnOpen()
    {
        if (Get<FileItem>(_files) is not { } f) { Dialogs.Info(this, T("files.select")); return; }
        if (f.Type == "d") { LoadFolder(f.Path); Dialogs.FocusRow(_files); }
        else OnHistory(this, new RoutedEventArgs());
    }

    private void OnOpenFolder(object s, RoutedEventArgs e) => OnOpen();

    private void OnUp(object s, RoutedEventArgs e)
    {
        if (_path.Length == 0) return;
        bool root = _snaps.FirstOrDefault(p => p.Id == Point)?.Roots.Any(r => PathRules.Same(r, _path)) ?? true;
        LoadFolder(root ? "" : PathRules.Parent(_path));
        Dialogs.FocusRow(_files);
    }

    private void OnSearchKey(object s, KeyEventArgs e) { if (e.Key == Key.Enter) OnSearch(s, e); }

    private void OnSearch(object s, RoutedEventArgs e)
    {
        var text = SearchBox.Text.Trim();
        if (text.Length == 0 || Point == 0) { LoadFolder(_path); return; }
        long id = Point;
        var l = Dialogs.Run(this, Tr.PlainText("files.searchButton"), (r, _, _) => r.Search(id, text));
        if (l == null) return;
        ShowFiles(l, true);
        if (l.Count == 0) Dialogs.Info(this, T("files.found", 0));
        else { Dialogs.FocusRow(_files); Say(T("files.found", l.Count)); }
    }

    private void RestoreFiles(string? target)
    {
        var paths = _files.SelectedItems.Cast<Row>().Select(r => ((FileItem)r.Data).Path).ToArray();
        if (paths.Length == 0) { Dialogs.Info(this, T("files.select")); return; }
        if (RestoreWindow.Open(this, T("restore.filesTitle", Point), new RestoreOptions { Snapshot = Point, Paths = paths, Target = target })) Reload();
    }

    private string? ChooseFolder(string title)
    {
        var d = new OpenFolderDialog { Title = title };
        return d.ShowDialog(this) == true ? d.FolderName : null;
    }

    private void OnRestoreFiles(object s, RoutedEventArgs e) => RestoreFiles(null);

    private void OnRestoreFilesTo(object s, RoutedEventArgs e)
    {
        if (_files.SelectedItem == null) { Dialogs.Info(this, T("files.select")); return; }
        if (ChooseFolder(T("files.target")) is { } t) RestoreFiles(t);
    }

    private void OnHistory(object s, RoutedEventArgs e)
    {
        if (Get<FileItem>(_files) is not { Type: "f" } f) { Dialogs.Info(this, T("files.selectFile")); return; }
        var h = Dialogs.Run(this, Tr.PlainText("files.history"), (r, _, _) => r.History(f.Path));
        if (h == null) return;
        var title = T("files.historyTitle", f.Name);
        var list = Dialogs.List(title, ("col.modified", 150), ("col.size", 90), ("tab.points", 260));
        list.SelectionMode = SelectionMode.Single;
        Dialogs.Fill(list, h.Select(v => new Row(v, ("col.modified", Date(v.ModifiedUtc)), ("col.size", Size(v.Size)), ("tab.points", $"{v.Snapshot}. {Date(v.SnapshotUtc)}"))));
        var w = Dialogs.Frame(this, title, list, 640, 400, out var b);
        void Go(string? target)
        {
            if (Get<FileVersion>(list) is not { } v) return;
            w.Close();
            if (RestoreWindow.Open(this, T("restore.filesTitle", v.Snapshot), new RestoreOptions { Snapshot = v.Snapshot, Paths = [f.Path], Target = target })) Reload();
        }
        b.Children.Add(Dialogs.Button("files.historyRestore", () => Go(null)));
        b.Children.Add(Dialogs.Button("files.restoreTo", () => { if (ChooseFolder(T("files.target")) is { } t) Go(t); }));
        var close = Dialogs.Button("close", w.Close); close.IsCancel = true; b.Children.Add(close);
        w.Loaded += (_, _) => Dialogs.FocusRow(list);
        w.ShowDialog();
    }

    // ---- Registro ----

    private void OnTab(object s, SelectionChangedEventArgs e) { if (e.OriginalSource == Tabs && IsLoaded && Tabs.SelectedIndex == 2) LoadLog(); }
    private void OnLogKind(object s, SelectionChangedEventArgs e) { if (IsLoaded) LoadLog(); }
    private void OnFilterKey(object s, KeyEventArgs e) { if (e.Key == Key.Enter) LoadLog(); }
    private void OnFilter(object s, RoutedEventArgs e) => LoadLog();

    private void LoadLog()
    {
        bool files = LogKind.SelectedIndex == 0;
        ChangesHost.Visibility = FilterPanel.Visibility = files ? Visibility.Visible : Visibility.Collapsed;
        OpsHost.Visibility = files ? Visibility.Collapsed : Visibility.Visible;
        var text = Filter.Text.Trim();
        if (files)
        {
            if (Dialogs.Run(this, T("loading"), (r, _, _) => r.Changes(text)) is { } l)
                Dialogs.Fill(_changes, l.Select(c => new Row(c, ("col.date", Date(c.Utc)), ("col.action", T("change." + c.Kind)),
                    ("col.path", c.Path + (c.OldPath == null ? "" : ", " + T("log.renamedFrom", c.OldPath))))));
        }
        else if (Dialogs.Run(this, T("loading"), (r, _, _) => r.Operations()) is { } l)
            Dialogs.Fill(_ops, l.Select(o => new Row(o, ("col.date", Date(o.Utc)), ("col.action", T("op." + o.Kind)), ("col.result", T(o.Ok ? "log.okYes" : "log.okNo")), ("col.detail", o.Detail))));
        Say(T("files.items", (files ? _changes : _ops).Items.Count));
    }

    // ---- Configuración ----

    private Config _config = new();

    private void ShowConfig(Config c)
    {
        _config = c;
        Roots.Items.Clear();
        foreach (var r in c.Roots) Roots.Items.Add(r);
        Exclusions.Text = string.Join(Environment.NewLine, c.Exclusions);
        Mode.SelectedIndex = Math.Max(0, Array.IndexOf(Modes, c.Schedule));
        Lang.SelectedIndex = Math.Max(0, Array.IndexOf(Langs, c.Language));
        Minutes.Text = c.IntervalMinutes.ToString(); Daily.Text = c.DailyTime;
        OnStart.IsChecked = c.SnapshotOnStart; MonitorBox.IsChecked = c.Monitor;
        KeepLast.Text = c.KeepLast.ToString(); KeepDays.Text = c.KeepDays.ToString(); MaxMb.Text = c.MaxStoreMb.ToString();
    }

    private void OnMode(object s, SelectionChangedEventArgs e)
    {
        if (Minutes == null || Daily == null || OnStart == null) return;
        Minutes.IsEnabled = Mode.SelectedIndex == 1; Daily.IsEnabled = Mode.SelectedIndex == 2; OnStart.IsEnabled = Mode.SelectedIndex != 0;
    }

    private void OnAddRoot(object s, RoutedEventArgs e)
    {
        if (ChooseFolder(Tr.PlainText("set.add")) is not { } f) return;
        if (!Roots.Items.Contains(f)) Roots.Items.Add(f);
        Roots.SelectedItem = f;
    }

    private void OnRemoveRoot(object s, RoutedEventArgs e)
    {
        foreach (var x in Roots.SelectedItems.Cast<object>().ToList()) Roots.Items.Remove(x);
        if (Roots.Items.Count > 0) Roots.SelectedIndex = 0;
        Roots.Focus();
    }

    private void OnWhole(object s, RoutedEventArgs e) { Roots.Items.Clear(); Roots.Items.Add(Path.GetPathRoot(Environment.SystemDirectory)!); }

    private bool Number(TextBox box, out int value)
    {
        if (int.TryParse(box.Text.Trim(), out value)) return true;
        Dialogs.Error(this, T("set.number", System.Windows.Automation.AutomationProperties.GetName(box)));
        box.Focus(); box.SelectAll();
        return false;
    }

    private void OnSave(object s, RoutedEventArgs e)
    {
        if (!Number(Minutes, out var min) || !Number(KeepLast, out var last) || !Number(KeepDays, out var days) || !Number(MaxMb, out var mb)) return;
        var c = new Config
        {
            Roots = Roots.Items.Cast<string>().ToArray(), Exclusions = Exclusions.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
            Schedule = Modes[Mode.SelectedIndex], Language = Langs[Lang.SelectedIndex], IntervalMinutes = min, DailyTime = Daily.Text.Trim(),
            SnapshotOnStart = OnStart.IsChecked == true, Monitor = MonitorBox.IsChecked == true, KeepLast = last, KeepDays = days, MaxStoreMb = mb,
            MinFreePercent = _config.MinFreePercent, ChangeDays = _config.ChangeDays, UseVss = _config.UseVss,
        };
        bool lang = c.Language != _config.Language;
        var saved = Dialogs.Run(this, Tr.PlainText("set.save"), (r, _, _) => { r.SaveConfig(c); return r.LoadConfig(); });
        if (saved == null) return;
        ShowConfig(saved);
        Dialogs.Info(this, T("set.saved") + (lang ? "\n" + T("set.restartLang") : ""));
    }

    // ---- Menú ----

    private void OnExit(object s, RoutedEventArgs e) => Close();

    private void OnVerify(object s, RoutedEventArgs e)
    {
        var v = Dialogs.Run(this, Tr.PlainText("menu.verify"), (r, p, c) => r.Verify(p, c));
        if (v == null) return;
        if (v.Damaged.Length == 0) Dialogs.Info(this, T("verify.ok", v.Objects, Size(v.Bytes)));
        else Dialogs.Error(this, T("verify.bad", v.Damaged.Length) + "\n" + string.Join("\n", v.AffectedFiles));
    }

    private void OnPrune(object s, RoutedEventArgs e)
    {
        var x = Dialogs.Run(this, Tr.PlainText("menu.prune"), (r, _, _) => r.Prune(r.LoadConfig()));
        if (x == null) return;
        Reload();
        Dialogs.Info(this, T("points.deleted", x.Snapshots, Size(x.FreedBytes)));
    }

    private void OnBootInstall(object s, RoutedEventArgs e)
    {
        if (!Dialogs.Ask(this, T("boot.installAsk"))) return;
        if (Dialogs.Run(this, Tr.PlainText("menu.bootInstall"), (r, _, _) => { BootRecovery.Install(r); return "ok"; }) == null) return;
        Reload();
        Dialogs.Info(this, T("boot.installed"));
    }

    private void OnBootCancel(object s, RoutedEventArgs e)
    {
        if (Dialogs.Run(this, Tr.PlainText("menu.bootCancel"), (r, _, _) => { BootRecovery.Cancel(r); return "ok"; }) != null) Reload();
    }

    private void OnManual(object s, RoutedEventArgs e)
    {
        var f = Path.Combine(AppContext.BaseDirectory, "docs", I18n.Current == "es" ? "manual.es.html" : "manual.en.html");
        Process.Start(new ProcessStartInfo(File.Exists(f) ? f : "https://github.com/agustinm411/OpenGoBack/tree/main/docs") { UseShellExecute = true });
    }

    private void OnAbout(object s, RoutedEventArgs e) => Dialogs.Info(this, T("about.text", Api.Version, _status?.DataDir ?? ""));
}
