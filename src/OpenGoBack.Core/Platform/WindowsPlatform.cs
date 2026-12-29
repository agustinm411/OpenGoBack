// SPDX-License-Identifier: GPL-2.0-only
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace OpenGoBack.Core.Platform;

[SupportedOSPlatform("windows")]
public sealed unsafe partial class WindowsPlatform : IPlatform
{
    private const long KeepAttributes = 0x1 | 0x2 | 0x4 | 0x10 | 0x20 | 0x2000; // R H S Directory Archive NotIndexed
    private const FileAttributes RecallOnAccess = (FileAttributes)0x400000;
    private const int DelayUntilReboot = 4, ReplaceExisting = 1;

    public bool IsElevated { get; }

    public WindowsPlatform()
    {
        using var id = WindowsIdentity.GetCurrent();
        IsElevated = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        if (IsElevated)
            foreach (var p in new[] { "SeBackupPrivilege", "SeRestorePrivilege", "SeSecurityPrivilege", "SeTakeOwnershipPrivilege" })
                EnablePrivilege(p);
    }

    public FileMeta? Stat(string live)
    {
        FileAttributes a;
        try { a = File.GetAttributes(live); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }

        bool dir = a.HasFlag(FileAttributes.Directory);
        FileSystemInfo fi = dir ? new DirectoryInfo(live) : new FileInfo(live);
        string? link = a.HasFlag(FileAttributes.ReparsePoint) ? fi.LinkTarget : null;
        if (link == null && (a.HasFlag(FileAttributes.Offline) || a.HasFlag(RecallOnAccess)))
            return new FileMeta('o', 0, 0, 0, 0, 0, 0, null, null); // archivo solo en la nube
        char type = link != null ? 'l' : dir ? 'd' : 'f';
        return new FileMeta(type, type == 'f' ? ((FileInfo)fi).Length : 0,
            (fi.LastWriteTimeUtc.Ticks - DateTime.UnixEpoch.Ticks) * 100, 0,
            (long)a & KeepAttributes, 0, 0, link, type == 'l' ? null : ReadSddl(live, dir));
    }

    private static string? ReadSddl(string live, bool dir)
    {
        const AccessControlSections s = AccessControlSections.Access | AccessControlSections.Owner | AccessControlSections.Group;
        try
        {
            FileSystemSecurity sec = dir ? new DirectorySecurity(live, s) : new FileSecurity(live, s);
            return sec.GetSecurityDescriptorSddlForm(s);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    public Stream OpenRead(string live) => Open(live, 0x80000000, 7, 3);
    public Stream CreateTemp(string live) => Open(live, 0x40000000, 0, 1);

    // FILE_FLAG_BACKUP_SEMANTICS permite leer y escribir archivos protegidos si hay privilegios de copia.
    private static FileStream Open(string live, uint access, uint share, uint mode)
    {
        var h = CreateFileW(Long(live), access, share, 0, mode, 0x02000000 | 0x08000000, 0);
        if (h.IsInvalid) throw Fail(live);
        return new FileStream(h, access == 0x80000000 ? FileAccess.Read : FileAccess.Write, 1);
    }

    private static string Long(string p) => p.StartsWith(@"\\") ? p : @"\\?\" + Path.GetFullPath(p);

    private static Exception Fail(string live)
    {
        int e = Marshal.GetLastPInvokeError();
        var msg = new Win32Exception(e).Message + ": " + live;
        return e == 5 ? new UnauthorizedAccessException(msg) : new IOException(msg);
    }

    public void CreateLink(string live, FileMeta meta)
    {
        if ((meta.Mode & (long)FileAttributes.Directory) != 0) Directory.CreateSymbolicLink(live, meta.Link!);
        else File.CreateSymbolicLink(live, meta.Link!);
    }

    public string? Apply(string live, FileMeta m)
    {
        if (m.Type == 'l') return null;
        string? warn = null;
        bool dir = m.Type == 'd';
        var time = new DateTime(DateTime.UnixEpoch.Ticks + m.MtimeNs / 100, DateTimeKind.Utc);
        try
        {
            if (dir) Directory.SetLastWriteTimeUtc(live, time); else File.SetLastWriteTimeUtc(live, time);
            File.SetAttributes(live, (FileAttributes)(m.Mode & ~(long)FileAttributes.Directory) is 0 ? FileAttributes.Normal
                : (FileAttributes)(m.Mode & ~(long)FileAttributes.Directory));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { warn = e.Message; }

        if (m.Extra != null && m.Extra != ReadSddl(live, dir))
        {
            // Sin privilegio de restauración no se puede fijar el propietario: se intenta solo la lista de acceso.
            foreach (var s in new[] { AccessControlSections.Access | AccessControlSections.Owner | AccessControlSections.Group, AccessControlSections.Access })
            {
                try
                {
                    if (dir)
                    {
                        var d = new DirectorySecurity(); d.SetSecurityDescriptorSddlForm(m.Extra, s);
                        new DirectoryInfo(live).SetAccessControl(d);
                    }
                    else
                    {
                        var f = new FileSecurity(); f.SetSecurityDescriptorSddlForm(m.Extra, s);
                        new FileInfo(live).SetAccessControl(f);
                    }
                    return warn;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or PrivilegeNotHeldException or ArgumentException)
                {
                    warn = e.Message + ": " + live;
                }
            }
        }
        return warn;
    }

    public ReplaceResult Replace(string temp, string live)
    {
        ClearReadOnly(live);
        if (MoveFileExW(Long(temp), Long(live), ReplaceExisting)) return ReplaceResult.Done;
        // Archivo en uso: Windows termina el reemplazo en el próximo arranque.
        if (IsElevated && MoveFileExW(Long(temp), Long(live), ReplaceExisting | DelayUntilReboot)) return ReplaceResult.PendingReboot;
        throw Fail(live);
    }

    private static void ClearReadOnly(string live)
    {
        try
        {
            if (File.Exists(live) && File.GetAttributes(live).HasFlag(FileAttributes.ReadOnly))
                File.SetAttributes(live, FileAttributes.Normal);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Replace informará el error */ }
    }

    public void DeleteFile(string live)
    {
        ClearReadOnly(live);
        // Un enlace a carpeta se elimina como carpeta, sin tocar su destino.
        if (Directory.Exists(live)) Directory.Delete(live);
        else File.Delete(live);
    }

    public void DeleteDirectory(string live)
    {
        if (!Directory.Exists(live)) return;
        File.SetAttributes(live, FileAttributes.Normal);
        Directory.Delete(live);
    }

    public IReadOnlySet<string> SkippedMounts() => new HashSet<string>();
    public void Flush(string dir) { /* cada objeto se vacía a disco al escribirlo */ }

    public void RestrictDirectory(string dir)
    {
        var s = new DirectorySecurity();
        s.SetAccessRuleProtection(true, false);
        using var me = WindowsIdentity.GetCurrent();
        var sids = new List<SecurityIdentifier>
        {
            new(WellKnownSidType.LocalSystemSid, null), new(WellKnownSidType.BuiltinAdministratorsSid, null),
        };
        if (!IsElevated && me.User != null) sids.Add(me.User);
        foreach (var sid in sids)
            s.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(dir).SetAccessControl(s);
    }

    private static void EnablePrivilege(string name)
    {
        if (!OpenProcessToken(Process.GetCurrentProcess().Handle, 0x28, out var tok)) return;
        using (tok)
        {
            var tp = new TokenPrivileges { Count = 1, Attributes = 2 };
            if (LookupPrivilegeValueW(null, name, out tp.Luid)) AdjustTokenPrivileges(tok, false, &tp, 0, 0, 0);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TokenPrivileges { public uint Count; public long Luid; public uint Attributes; }

    [LibraryImport("kernel32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string n, uint access, uint share, nint sec, uint disp, uint flags, nint tmpl);
    [LibraryImport("kernel32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool MoveFileExW(string a, string b, int flags);
    [LibraryImport("advapi32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool OpenProcessToken(nint p, uint access, out SafeAccessTokenHandle t);
    [LibraryImport("advapi32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool LookupPrivilegeValueW(string? sys, string name, out long luid);
    [LibraryImport("advapi32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool AdjustTokenPrivileges(SafeAccessTokenHandle t, [MarshalAs(UnmanagedType.Bool)] bool off, TokenPrivileges* p, uint n, nint prev, nint len);
}

/// <summary>Instantáneas de volumen (VSS) para leer archivos abiertos de forma coherente.</summary>
[SupportedOSPlatform("windows")]
public sealed class VolumeShadow : IDisposable
{
    public string Drive { get; }
    public string DevicePath { get; }
    private readonly string _id;

    private VolumeShadow(string drive, string id, string device) { Drive = drive; _id = id; DevicePath = device + "\\"; }

    public static VolumeShadow Create(string drive)
    {
        if (drive.Length != 3 || !char.IsAsciiLetter(drive[0]) || drive[1..] != ":\\") throw new ArgumentException(drive);
        var o = Run("$ErrorActionPreference='Stop';" +
            $"$r=Invoke-CimMethod -ClassName Win32_ShadowCopy -MethodName Create -Arguments @{{Volume='{drive}';Context='ClientAccessible'}};" +
            "if($r.ReturnValue -ne 0){throw \"VSS $($r.ReturnValue)\"};" +
            "$s=Get-CimInstance Win32_ShadowCopy -Filter \"ID='$($r.ShadowID)'\";$s.ID;$s.DeviceObject")
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (o.Length < 2 || !Guid.TryParse(o[0], out _)) throw new IOException("VSS: " + string.Join(' ', o));
        return new VolumeShadow(drive, o[0], o[1]);
    }

    public void Dispose()
    {
        try { Run($"Get-CimInstance Win32_ShadowCopy -Filter \"ID='{_id}'\" | Remove-CimInstance"); }
        catch (IOException) { /* Windows recicla las instantáneas antiguas */ }
    }

    private static string Run(string script)
    {
        var exe = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var si = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", script }) si.ArgumentList.Add(a);
        using var p = Process.Start(si)!;
        var err = p.StandardError.ReadToEndAsync();
        var o = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new IOException(err.Result.Trim());
        return o;
    }
}
