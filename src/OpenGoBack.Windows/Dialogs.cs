// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using OpenGoBack.Core;

namespace OpenGoBack.Windows;

/// <summary>Avisos, listas y tareas largas con progreso.</summary>
internal static class Dialogs
{
    public static void Info(Window? owner, string text) => Show(owner, text, "OpenGoBack", MessageBoxImage.Information);
    public static void Error(Window? owner, string text) => Show(owner, text, I18n.T("error"), MessageBoxImage.Error);

    private static void Show(Window? owner, string text, string title, MessageBoxImage icon)
    {
        if (text.Count(c => c == '\n') > 15 || text.Length > 1500)
        {
            var box = new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 0, 0, 12) };
            AutomationProperties.SetName(box, title);
            var w = Frame(owner, title, box, 640, 420, out var buttons);
            var ok = Button("ok", w.Close); ok.IsDefault = ok.IsCancel = true;
            buttons.Children.Add(ok);
            w.Loaded += (_, _) => box.Focus();
            w.ShowDialog();
        }
        else if (owner is { IsLoaded: true }) MessageBox.Show(owner, text, title, MessageBoxButton.OK, icon);
        else MessageBox.Show(text, title, MessageBoxButton.OK, icon);
    }

    public static bool Ask(Window owner, string text) =>
        MessageBox.Show(owner, text, "OpenGoBack", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    public static Button Button(string key, Action action)
    {
        var b = new Button { Content = Tr.Access(key), Style = (Style)Application.Current.FindResource("Act") };
        b.Click += (_, _) => action();
        return b;
    }

    /// <summary>Tres filas: superior, central (ocupa lo que sobra) e inferior.</summary>
    public static Grid Stack(UIElement? top, UIElement middle, UIElement bottom)
    {
        var g = new Grid();
        foreach (var h in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) g.RowDefinitions.Add(new RowDefinition { Height = h });
        if (top != null) g.Children.Add(top);
        Grid.SetRow(middle, 1); g.Children.Add(middle);
        Grid.SetRow(bottom, 2); g.Children.Add(bottom);
        return g;
    }

    public static Window Frame(Window? owner, string title, UIElement body, double w, double h, out WrapPanel buttons)
    {
        // El orden de los hijos es el orden de tabulación y de lectura: primero el contenido, después los botones.
        buttons = new WrapPanel();
        var grid = Stack(null, body, buttons);
        grid.Margin = new(16);
        var win = new Window
        {
            Title = title, Content = grid, Width = w, Height = h, MinWidth = Math.Min(w, 420), MinHeight = Math.Min(h, 200), ShowInTaskbar = false,
            WindowStartupLocation = owner is { IsLoaded: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
        };
        if (owner is { IsLoaded: true }) win.Owner = owner;
        return win;
    }

    public static ListView List(string name, params (string Key, double Width)[] cols)
    {
        var g = new GridView { AllowsColumnReorder = false };
        for (int i = 0; i < cols.Length; i++)
            g.Columns.Add(new GridViewColumn { Header = I18n.T(cols[i].Key), Width = cols[i].Width, DisplayMemberBinding = new Binding($"Cells[{i}]") });
        var l = new ListView { View = g, ItemContainerStyle = (Style)Application.Current.FindResource("Row"), Margin = new(0, 0, 0, 12) };
        AutomationProperties.SetName(l, name);
        return l;
    }

    /// <summary>Carga filas y conserva la posición, el foco y la selección.</summary>
    public static void Fill(ListView l, IEnumerable<Row> rows, bool reset = false)
    {
        int keep = reset ? 0 : Math.Max(0, l.SelectedIndex);
        bool focus = l.IsKeyboardFocusWithin;
        l.ItemsSource = rows.ToList();
        if (l.Items.Count == 0) return;
        l.SelectedIndex = Math.Min(keep, l.Items.Count - 1);
        if (focus) FocusRow(l);
    }

    public static void FocusRow(ListView l)
    {
        if (l.SelectedItem == null) { l.Focus(); return; }
        l.UpdateLayout();
        l.ScrollIntoView(l.SelectedItem);
        if (l.ItemContainerGenerator.ContainerFromItem(l.SelectedItem) is ListViewItem i) i.Focus(); else l.Focus();
    }

    public static (string Label, bool Pinned)? Edit(Window owner, string title, string label, bool? pinned)
    {
        var p = new StackPanel();
        var t = new TextBox { Text = label, Margin = new(0, 0, 0, 12) };
        p.Children.Add(new Label { Content = Tr.Access("points.createPrompt"), Target = t, Padding = new(0, 0, 0, 6) });
        p.Children.Add(t);
        AutomationProperties.SetName(t, Tr.PlainText("points.createPrompt"));
        var c = new CheckBox { Content = Tr.Access("points.pin"), IsChecked = pinned };
        if (pinned != null) p.Children.Add(c);
        var w = Frame(owner, title, p, 500, pinned == null ? 200 : 240, out var b);
        var ok = Button("ok", () => w.DialogResult = true); ok.IsDefault = true;
        var no = Button("cancel", w.Close); no.IsCancel = true;
        b.Children.Add(ok); b.Children.Add(no);
        w.Loaded += (_, _) => { t.Focus(); t.SelectAll(); };
        return w.ShowDialog() == true ? (t.Text, c.IsChecked == true) : null;
    }

    /// <summary>Ejecuta una operación fuera del hilo de la interfaz. Devuelve default si falla o se cancela, y avisa.</summary>
    public static T? Run<T>(Window owner, string title, Func<Repository, Action<Progress>, CancellationToken, T> work) where T : class
    {
        using var cts = new CancellationTokenSource();
        var text = new TextBlock { Text = I18n.T("working"), Margin = new(0, 0, 0, 12) };
        var bar = new ProgressBar { Height = 12, IsIndeterminate = true, Margin = new(0, 0, 0, 16) };
        AutomationProperties.SetName(bar, title);
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        var p = new StackPanel { Children = { text, bar } };
        var w = Frame(owner, title, p, 520, 190, out var buttons);
        w.ResizeMode = ResizeMode.NoResize;
        bool done = false;
        Button cancel = null!;
        cancel = Button("cancel", () => { cancel.IsEnabled = false; text.Text = I18n.T("cancelling"); cts.Cancel(); });
        cancel.IsCancel = false;
        buttons.Children.Add(cancel);
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && cancel.IsEnabled) { cancel.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); e.Handled = true; } };
        w.Closing += (_, e) => { if (!done) { e.Cancel = true; cts.Cancel(); } };

        T? result = null;
        Exception? error = null;
        string phase = "";
        var last = DateTime.MinValue;
        void Report(Progress x)
        {
            if ((DateTime.UtcNow - last).TotalMilliseconds < 150) return;
            last = DateTime.UtcNow;
            w.Dispatcher.BeginInvoke(() =>
            {
                if (cts.IsCancellationRequested) return;
                text.Text = I18n.T("phase." + x.Phase) + (x.Done > 0 ? $" ({x.Done}{(x.Total > 0 ? " / " + x.Total : "")})" : "");
                bar.IsIndeterminate = x.Total <= 0;
                if (x.Total > 0) bar.Value = 100.0 * x.Done / x.Total;
                // El lector anuncia solo los cambios de fase, no cada archivo.
                if (phase != x.Phase) { phase = x.Phase; Announce(text); }
            });
        }
        var task = Task.Run(() =>
        {
            try { using var r = new Repository(App.DataDir); result = work(r, Report, cts.Token); }
            catch (OperationCanceledException) { error = new OgbException("cancelled"); }
            catch (Exception e) { error = e; }
        });
        // Las operaciones cortas terminan sin mostrar una ventana que distraiga.
        if (!task.Wait(250))
        {
            w.Loaded += async (_, _) => { cancel.Focus(); await task; done = true; w.Close(); };
            w.ShowDialog();
        }
        if (error != null) Error(owner, error.Message);
        return result;
    }

    public static void Announce(UIElement e) =>
        (UIElementAutomationPeer.FromElement(e) ?? UIElementAutomationPeer.CreatePeerForElement(e))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
}
