// SPDX-License-Identifier: GPL-2.0-only
using System.Text.Json.Serialization;
using OpenGoBack.Core.Platform;

namespace OpenGoBack.Core;

/// <summary>Error previsto. El mensaje se traduce con la clave "err.CODE".</summary>
public sealed class OgbException(string code, params object[] args) : Exception(I18n.T("err." + code, args))
{
    public string Code { get; } = code;
}

public sealed record Snapshot(long Id, DateTime CreatedUtc, string Label, string Kind, bool Pinned,
    long Files, long TotalBytes, long AddedBytes, int Changes, int Skipped, string[] Roots, string[] Exclusions);

/// <summary>Una versión de una ruta, vigente entre dos instantáneas.</summary>
public sealed record Entry(long Id, string Path, FileMeta Meta, byte[] Content);

public sealed record FileItem(string Path, string Name, string Type, long Size, DateTime ModifiedUtc);
public sealed record FileVersion(long Snapshot, DateTime SnapshotUtc, long Size, DateTime ModifiedUtc);
public sealed record SkippedItem(string Path, string Reason);
public sealed record ChangeEvent(long Id, DateTime Utc, string Kind, string Path, string? OldPath);
public sealed record Operation(long Id, DateTime Utc, string Kind, string Detail, bool Ok);
public sealed record DiffItem(string Path, string Kind, long OldSize, long NewSize);

/// <summary>Action: create, replace, meta o delete.</summary>
public sealed record PlanItem(string Action, string Path, string Type, long Size);

public sealed record RestorePlan(long Snapshot, int Create, int Replace, int Meta, int Delete, long Bytes, PlanItem[] Items);
public sealed record RestoreResult(long Snapshot, long SafetySnapshot, int Restored, int Deleted, int PendingReboot, string[] Errors);
public sealed record VerifyResult(int Objects, long Bytes, string[] Damaged, int Orphans, string[] AffectedFiles);
public sealed record PruneResult(int Snapshots, long FreedBytes);
public sealed record Progress(string Phase, string Path, long Done, long Total);

public sealed record Status(string Version, string DataDir, bool Elevated, bool DaemonRunning, bool Configured, int Snapshots,
    long StoreBytes, long FreeBytes, DateTime? LastSnapshotUtc, bool BootRecovery, long PendingBootRestore);

public sealed class RestoreOptions
{
    public long Snapshot { get; set; }
    /// <summary>Rutas elegidas; vacío = toda la instantánea.</summary>
    public string[] Paths { get; set; } = [];
    /// <summary>Carpeta alternativa; null = ubicación original.</summary>
    public string? Target { get; set; }
    /// <summary>Elimina lo creado después de la instantánea.</summary>
    public bool Mirror { get; set; }
    /// <summary>Crea antes una instantánea de seguridad.</summary>
    public bool Safety { get; set; } = true;
}

public sealed class Config
{
    public string Language { get; set; } = "auto";
    public string[] Roots { get; set; } = [];
    public string[] Exclusions { get; set; } = [];
    /// <summary>off, interval o daily.</summary>
    public string Schedule { get; set; } = "interval";
    public int IntervalMinutes { get; set; } = 60;
    public string DailyTime { get; set; } = "13:00";
    public bool SnapshotOnStart { get; set; }
    public bool Monitor { get; set; } = true;
    public int KeepLast { get; set; } = 50;
    public int KeepDays { get; set; }
    public long MaxStoreMb { get; set; }
    public int MinFreePercent { get; set; } = 5;
    public int ChangeDays { get; set; } = 30;
    public bool UseVss { get; set; } = true;

    public void Validate()
    {
        Roots = Roots.Select(r => r.Trim()).Where(r => r.Length > 0).Select(PathRules.Normalize).Distinct(PathRules.Comparer).ToArray();
        // Una carpeta contenida en otra ya está protegida.
        Roots = Roots.Where(r => !Roots.Any(o => !PathRules.Same(o, r) && PathRules.IsUnder(r, o))).ToArray();
        Exclusions = Exclusions.Select(r => r.Trim()).Where(r => r.Length > 0).Distinct().ToArray();
        if (Schedule is not ("off" or "interval" or "daily")) throw new OgbException("config", "schedule");
        if (IntervalMinutes is < 5 or > 43200) throw new OgbException("interval");
        if (!TimeOnly.TryParseExact(DailyTime, "HH:mm", out _)) throw new OgbException("dailyTime");
        if (KeepLast < 0 || KeepDays < 0 || MaxStoreMb < 0) throw new OgbException("retention");
        if (MinFreePercent is < 0 or > 50) throw new OgbException("minFree");
        if (ChangeDays is < 1 or > 3650) throw new OgbException("changeDays");
        if (Language != "auto" && !I18n.Languages.Contains(Language)) throw new OgbException("config", "language");
    }

    public static Config Default(bool elevated)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
            return new Config
            {
                Roots = [elevated ? Path.GetDirectoryName(home) ?? home : home],
                Exclusions =
                [
                    @"C:\pagefile.sys", @"C:\hiberfil.sys", @"C:\swapfile.sys", @"C:\DumpStack.log.tmp", "$Recycle.Bin", "System Volume Information",
                    @"C:\Windows\Temp", @"C:\Users\*\AppData\Local\Temp", @"C:\Users\*\AppData\Local\Microsoft\Windows\INetCache",
                    @"C:\Users\*\AppData\Local\Microsoft\WindowsApps", "node_modules",
                ],
            };
        return new Config
        {
            Roots = elevated ? ["/etc", "/home"] : [home],
            Exclusions =
            [
                "/proc", "/sys", "/dev", "/run", "/tmp", "/var/tmp", "/mnt", "/media", "lost+found", "/swapfile", "/swap.img",
                "/boot/opengoback", "/boot/grub/grubenv", ".cache", ".Trash-*", "/home/*/.local/share/Trash", "node_modules",
            ],
        };
    }
}

/// <summary>Restauración pedida para el próximo arranque.</summary>
public sealed class PendingBoot
{
    public long Snapshot { get; set; }
    public bool Mirror { get; set; } = true;
    public bool Safety { get; set; } = true;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(Config)), JsonSerializable(typeof(PendingBoot)), JsonSerializable(typeof(RestoreOptions))]
[JsonSerializable(typeof(Status)), JsonSerializable(typeof(Progress)), JsonSerializable(typeof(Snapshot)), JsonSerializable(typeof(List<Snapshot>))]
[JsonSerializable(typeof(List<FileItem>)), JsonSerializable(typeof(List<FileVersion>)), JsonSerializable(typeof(List<SkippedItem>))]
[JsonSerializable(typeof(List<ChangeEvent>)), JsonSerializable(typeof(List<Operation>)), JsonSerializable(typeof(List<DiffItem>))]
[JsonSerializable(typeof(RestorePlan)), JsonSerializable(typeof(RestoreResult)), JsonSerializable(typeof(VerifyResult)), JsonSerializable(typeof(PruneResult))]
[JsonSerializable(typeof(string[])), JsonSerializable(typeof(Dictionary<string, string>))]
public sealed partial class OgbJson : JsonSerializerContext;
