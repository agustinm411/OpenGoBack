// SPDX-License-Identifier: GPL-2.0-only
namespace OpenGoBack.Core.Platform;

/// <summary>Tipos: f archivo, d carpeta, l enlace, o otro (dispositivo, socket, tubería).</summary>
public sealed record FileMeta(
    char Type, long Size, long MtimeNs, long CtimeNs,
    long Mode, long Uid, long Gid, string? Link, string? Extra, ulong Device = 0);

public enum ReplaceResult { Done, PendingReboot }

public interface IPlatform
{
    /// <summary>Metadatos sin seguir enlaces; null si la ruta no existe.</summary>
    FileMeta? Stat(string live);
    Stream OpenRead(string live);
    Stream CreateTemp(string live);
    void CreateLink(string live, FileMeta meta);
    /// <summary>Aplica permisos, propietario, atributos y fecha. Devuelve un aviso o null.</summary>
    string? Apply(string live, FileMeta meta);
    ReplaceResult Replace(string temp, string live);
    void DeleteFile(string live);
    void DeleteDirectory(string live);
    /// <summary>Puntos de montaje que no se deben recorrer (red y sistemas virtuales).</summary>
    IReadOnlySet<string> SkippedMounts();
    void Flush(string dir);
    void RestrictDirectory(string dir);
    bool IsElevated { get; }
}

public static class PlatformFactory
{
    public static IPlatform Current { get; } = OperatingSystem.IsWindows() ? new WindowsPlatform()
        : OperatingSystem.IsLinux() ? new LinuxPlatform()
        : throw new PlatformNotSupportedException("OpenGoBack: Windows / Linux");
}
