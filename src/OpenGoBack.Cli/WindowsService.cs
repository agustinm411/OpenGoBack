// SPDX-License-Identifier: GPL-2.0-only
using System.Runtime.Versioning;
using System.ServiceProcess;
using OpenGoBack.Core;

namespace OpenGoBack.Cli;

[SupportedOSPlatform("windows")]
internal sealed class WindowsService : ServiceBase
{
    private readonly Daemon _daemon;
    private readonly CancellationTokenSource _stop = new();
    private Task? _task;

    private WindowsService(Daemon d) { _daemon = d; ServiceName = "OpenGoBack"; CanShutdown = true; }

    public static void Start(Daemon d) { using var s = new WindowsService(d); Run(s); }

    protected override void OnStart(string[] args) => _task = Task.Run(() =>
    {
        try { _daemon.Run(_stop.Token); }
        catch (Exception e) { EventLog.WriteEntry(e.Message, System.Diagnostics.EventLogEntryType.Error); Environment.Exit(1); }
    });

    protected override void OnStop()
    {
        _stop.Cancel();
        _task?.Wait(TimeSpan.FromSeconds(30));
    }

    protected override void OnShutdown() => OnStop();
}
