// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;

namespace OpenGoBack.Core;

/// <summary>Enlace con el entorno de recuperación que instala packaging/ en el arranque.</summary>
public static class BootRecovery
{
    private const string GrubEntry = "opengoback-recovery";
    private static string WindowsId => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "OpenGoBack", "Recovery", "boot-id.txt");

    public static bool Installed => OperatingSystem.IsWindows() ? File.Exists(WindowsId)
        : File.Exists("/boot/opengoback/vmlinuz") && File.Exists("/boot/opengoback/initrd.img");

    /// <summary>Restaura en el próximo arranque, antes de cargar el sistema y sin intervención.</summary>
    public static void Schedule(Repository repo, PendingBoot p)
    {
        repo.GetSnapshot(p.Snapshot);
        if (!repo.Platform.IsElevated) throw new OgbException("elevation");
        if (!Installed) throw new OgbException("noBoot");
        repo.SavePending(p);
        try
        {
            if (OperatingSystem.IsWindows()) Run(Path.Combine(Environment.SystemDirectory, "bcdedit.exe"), "/bootsequence", ReadId());
            else Run("grub-reboot", GrubEntry);
        }
        catch { repo.SavePending(null); throw; }
        repo.Log("bootSchedule", p.Snapshot.ToString(), true);
    }

    /// <summary>Agrega el entorno de recuperación al menú de arranque, sin cambiar el arranque normal.</summary>
    public static void Install(Repository repo)
    {
        if (!repo.Platform.IsElevated) throw new OgbException("elevation");
        if (OperatingSystem.IsWindows())
            Run(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile", "-NonInteractive",
                "-ExecutionPolicy", "Bypass", "-File", Path.Combine(AppContext.BaseDirectory, "recovery", "install-recovery.ps1"));
        else Run("/usr/sbin/opengoback-boot", "install");
        repo.Log("bootInstall", "", true);
    }

    public static void Cancel(Repository repo)
    {
        if (repo.LoadPending() == null) return;
        repo.SavePending(null);
        try
        {
            if (OperatingSystem.IsWindows()) Run(Path.Combine(Environment.SystemDirectory, "bcdedit.exe"), "/deletevalue", "{bootmgr}", "bootsequence");
            else Run("grub-editenv", "-", "unset", "next_entry");
        }
        catch (OgbException) { /* sin pedido pendiente, el entorno solo muestra su menú */ }
        repo.Log("bootCancel", "", true);
    }

    private static string ReadId()
    {
        var id = File.ReadAllText(WindowsId).Trim();
        return Guid.TryParse(id, out _) ? id : throw new OgbException("noBoot");
    }

    private static void Run(string exe, params string[] args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args) { RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true })!;
            var e = p.StandardError.ReadToEndAsync();
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0) throw new OgbException("bootTool", (e.Result + o).Trim());
        }
        catch (System.ComponentModel.Win32Exception e) { throw new OgbException("bootTool", e.Message); }
    }
}
