// SPDX-License-Identifier: GPL-2.0-only
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace OpenGoBack.Core.Platform;

[SupportedOSPlatform("linux")]
public sealed unsafe partial class LinuxPlatform : IPlatform
{
    private const int AtFdCwd = -100, NoFollow = 0x100;
    private const int Enoent = 2, Enotdir = 20, Enodata = 61, Enotsup = 95;

    public bool IsElevated => geteuid() == 0;

    public FileMeta? Stat(string live)
    {
        byte* b = stackalloc byte[256];
        if (statx(AtFdCwd, live, NoFollow, 0x7ff, b) != 0)
        {
            int e = Marshal.GetLastPInvokeError();
            if (e is Enoent or Enotdir) return null;
            throw new IOException(new Win32Exception(e).Message + ": " + live);
        }
        ushort mode = *(ushort*)(b + 28);
        char type = (mode & 0xF000) switch { 0x8000 => 'f', 0x4000 => 'd', 0xA000 => 'l', _ => 'o' };
        string? link = type == 'l' ? ReadLink(live) : null;
        return new FileMeta(type,
            type == 'f' ? *(long*)(b + 40) : 0, Ns(b + 112), Ns(b + 96),
            mode & 0xFFF, *(uint*)(b + 20), *(uint*)(b + 24), link,
            type == 'o' ? null : ReadXattrs(live),
            ((ulong)*(uint*)(b + 136) << 32) | *(uint*)(b + 140));
    }

    private static long Ns(byte* p) => *(long*)p * 1_000_000_000 + *(uint*)(p + 8);

    private static string ReadLink(string live)
    {
        var buf = new byte[4096];
        nint n;
        fixed (byte* p = buf) n = readlink(live, p, buf.Length);
        if (n < 0) throw Fail(live);
        return Encoding.UTF8.GetString(buf, 0, (int)n);
    }

    private static Exception Fail(string live)
    {
        int e = Marshal.GetLastPInvokeError();
        var msg = new Win32Exception(e).Message + ": " + live;
        return e is 1 or 13 ? new UnauthorizedAccessException(msg) : new IOException(msg);
    }

    // Formato: nombre=base64, una línea por atributo, en orden estable.
    private static string? ReadXattrs(string live)
    {
        nint n = llistxattr(live, null, 0);
        if (n <= 0) return null;
        var names = new byte[n + 256];
        fixed (byte* p = names) n = llistxattr(live, p, names.Length);
        if (n <= 0) return null;
        var lines = new List<string>();
        foreach (var name in Encoding.UTF8.GetString(names, 0, (int)n).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            nint size = lgetxattr(live, name, null, 0);
            if (size < 0) continue;
            var v = new byte[size + 1];
            fixed (byte* p = v) size = lgetxattr(live, name, p, v.Length);
            if (size >= 0) lines.Add(name + "=" + Convert.ToBase64String(v, 0, (int)size));
        }
        lines.Sort(StringComparer.Ordinal);
        return lines.Count == 0 ? null : string.Join('\n', lines);
    }

    private static Dictionary<string, string> ParseXattrs(string? s) =>
        (s ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Split('=', 2)).ToDictionary(a => a[0], a => a[1]);

    public Stream OpenRead(string live) =>
        new FileStream(live, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);

    public Stream CreateTemp(string live) => new FileStream(live, new FileStreamOptions
    {
        Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, BufferSize = 1,
        UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
    });

    public void CreateLink(string live, FileMeta meta)
    {
        if (symlink(meta.Link!, live) != 0) throw Fail(live);
    }

    public string? Apply(string live, FileMeta m)
    {
        string? warn = null;
        void Check(int rc) { if (rc != 0) warn ??= Fail(live).Message; }

        var now = Stat(live) ?? throw new FileNotFoundException(live);
        if (now.Uid != m.Uid || now.Gid != m.Gid) Check(lchown(live, (uint)m.Uid, (uint)m.Gid));
        // Se aplica siempre después de lchown, que puede borrar setuid/setgid.
        if (m.Type != 'l') Check(chmod(live, (uint)m.Mode));
        if (now.Extra != m.Extra)
        {
            var want = ParseXattrs(m.Extra);
            foreach (var k in ParseXattrs(now.Extra).Keys)
                if (!want.ContainsKey(k)) lremovexattr(live, k);
            foreach (var (k, v) in want)
            {
                var data = Convert.FromBase64String(v);
                fixed (byte* p = data)
                    if (lsetxattr(live, k, p, data.Length, 0) != 0 && Marshal.GetLastPInvokeError() is not (Enotsup or Enodata))
                        warn ??= Fail(live).Message;
            }
        }
        long* t = stackalloc long[4];
        t[0] = t[2] = Math.DivRem(m.MtimeNs, 1_000_000_000, out long ns);
        if (ns < 0) { ns += 1_000_000_000; t[0]--; t[2]--; }
        t[1] = t[3] = ns;
        Check(utimensat(AtFdCwd, live, t, NoFollow));
        return warn;
    }

    public ReplaceResult Replace(string temp, string live)
    {
        if (rename(temp, live) != 0) throw Fail(live);
        return ReplaceResult.Done;
    }

    public void DeleteFile(string live)
    {
        if (unlink(live) != 0 && Marshal.GetLastPInvokeError() != Enoent) throw Fail(live);
    }

    public void DeleteDirectory(string live)
    {
        if (rmdir(live) != 0 && Marshal.GetLastPInvokeError() != Enoent) throw Fail(live);
    }

    private static readonly string[] Virtual =
    [
        "proc", "sysfs", "devtmpfs", "devpts", "tmpfs", "ramfs", "cgroup", "cgroup2", "securityfs", "debugfs", "tracefs",
        "pstore", "efivarfs", "bpf", "mqueue", "hugetlbfs", "configfs", "fusectl", "binfmt_misc", "autofs", "nsfs",
        "squashfs", "iso9660", "nfs", "nfs4", "cifs", "smb3", "smbfs", "9p", "ceph", "afs", "rpc_pipefs", "selinuxfs",
    ];

    public IReadOnlySet<string> SkippedMounts()
    {
        var set = new HashSet<string>();
        foreach (var line in File.ReadAllLines("/proc/self/mountinfo"))
        {
            var f = line.Split(' ');
            int dash = Array.IndexOf(f, "-");
            if (dash < 0 || dash + 1 >= f.Length) continue;
            var fs = f[dash + 1];
            if (Array.IndexOf(Virtual, fs) >= 0 || fs == "fuse" || fs.StartsWith("fuse."))
                set.Add(f[4].Replace("\\040", " ").Replace("\\011", "\t").Replace("\\012", "\n").Replace("\\134", "\\"));
        }
        return set;
    }

    public void Flush(string dir)
    {
        int fd = open(dir, 0x80000); // O_RDONLY | O_CLOEXEC
        if (fd < 0) throw Fail(dir);
        try { if (syncfs(fd) != 0) throw Fail(dir); }
        finally { close(fd); }
    }

    public void RestrictDirectory(string dir) => chmod(dir, 0x1C0); // 0700

    private const string C = "libc";
    [LibraryImport(C, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial int statx(int dfd, string path, int flags, uint mask, byte* buf);
    [LibraryImport(C, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial nint readlink(string path, byte* buf, nint n);
    [LibraryImport(C, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial int symlink(string target, string path);
    [LibraryImport(C, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial int lchown(string path, uint uid, uint gid);
    [LibraryImport(C, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial int chmod(string path, uint mode);
    [LibraryImport(C, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial int utimensat(int dfd, string path, long* times, int flags);
    [LibraryImport(C, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial int rename(string a, string b);
    [LibraryImport(C, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial int unlink(string path);
    [LibraryImport(C, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial int rmdir(string path);
    [LibraryImport(C, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial nint llistxattr(string path, byte* list, nint n);
    [LibraryImport(C, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial nint lgetxattr(string path, string name, byte* v, nint n);
    [LibraryImport(C, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial int lsetxattr(string path, string name, byte* v, nint n, int flags);
    [LibraryImport(C, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial int lremovexattr(string path, string name);
    [LibraryImport(C, SetLastError = true)] private static partial int syncfs(int fd);
    [LibraryImport(C, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial int open(string path, int flags);
    [LibraryImport(C)] private static partial int close(int fd);
    [LibraryImport(C)] private static partial uint geteuid();
}
