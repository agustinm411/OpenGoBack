// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using OpenGoBack.Core;

namespace OpenGoBack.Windows;

public partial class App : Application
{
    /// <summary>Carpeta de datos indicada con --data, o null para la normal.</summary>
    public static string? DataDir { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        for (int i = 0; i + 1 < e.Args.Length; i++) if (e.Args[i] == "--data") DataDir = e.Args[i + 1];
        DispatcherUnhandledException += (_, x) => { x.Handled = true; Dialogs.Error(MainWindow, x.Exception.Message); };
        I18n.Use("auto");
        try
        {
            using var r = new Repository(DataDir);
            I18n.Use(r.LoadConfig().Language);
        }
        catch (Exception x)
        {
            Dialogs.Error(null, x.Message);
            Shutdown(1);
            return;
        }
        MainWindow = new MainWindow();
        MainWindow.Show();
    }
}
