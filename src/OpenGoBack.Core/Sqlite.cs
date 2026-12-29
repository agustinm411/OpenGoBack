// SPDX-License-Identifier: GPL-2.0-only
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenGoBack.Core;

public sealed class SqliteException(int code, string message) : Exception($"SQLite {code}: {message}")
{
    public int Code { get; } = code;
}

/// <summary>
/// Enlace mínimo con SQLite. Usa la biblioteca del sistema (libsqlite3 en Linux,
/// winsqlite3 en Windows) para no depender de paquetes con licencia incompatible con GPL-2.0.
/// </summary>
public sealed unsafe partial class Sqlite : IDisposable
{
    private const string Lib = "ogb_sqlite3";
    private const int Ok = 0, RowReady = 100, Done = 101;
    private static readonly nint Transient = -1;
    private readonly Lock _gate = new();
    private nint _db;

    static Sqlite() => NativeLibrary.SetDllImportResolver(typeof(Sqlite).Assembly, Resolve);

    private static nint Resolve(string name, Assembly asm, DllImportSearchPath? path)
    {
        if (name != Lib) return 0;
        string[] names = OperatingSystem.IsWindows()
            ? ["winsqlite3.dll", "sqlite3.dll"]
            : ["libsqlite3.so.0", "libsqlite3.so"];
        foreach (var n in names)
            if (NativeLibrary.TryLoad(n, asm, path, out var h)) return h;
        throw new DllNotFoundException("SQLite: " + string.Join(", ", names));
    }

    public Sqlite(string file)
    {
        // READWRITE | CREATE | FULLMUTEX
        int rc = sqlite3_open_v2(file, out _db, 0x2 | 0x4 | 0x10000, 0);
        if (rc != Ok)
        {
            var ex = Error(rc);
            sqlite3_close_v2(_db);
            _db = 0;
            throw ex;
        }
        sqlite3_busy_timeout(_db, 30000);
    }

    private SqliteException Error(int rc) => new(rc, _db == 0 ? "?" : Marshal.PtrToStringUTF8(sqlite3_errmsg(_db)) ?? "?");

    /// <summary>Ejecuta un guion con varias sentencias, sin parámetros.</summary>
    public void Script(string sql)
    {
        lock (_gate)
        {
            int rc = sqlite3_exec(_db, sql, 0, 0, 0);
            if (rc != Ok) throw Error(rc);
        }
    }

    public int Exec(string sql, params object?[] args)
    {
        lock (_gate)
        {
            using var st = Prepare(sql);
            st.Run(args);
            return sqlite3_changes(_db);
        }
    }

    public List<T> Query<T>(string sql, Func<Row, T> map, params object?[] args)
    {
        lock (_gate)
        {
            using var st = Prepare(sql);
            st.Bind(args);
            var list = new List<T>();
            while (st.Step()) list.Add(map(new Row(st.Handle)));
            return list;
        }
    }

    public long Scalar(string sql, params object?[] args)
    {
        var r = Query(sql, x => x.Long(0), args);
        return r.Count == 0 ? 0 : r[0];
    }

    public void Transaction(Action body)
    {
        Script("BEGIN IMMEDIATE");
        try { body(); Script("COMMIT"); }
        catch
        {
            try { Script("ROLLBACK"); } catch (SqliteException) { /* ya deshecha por SQLite */ }
            throw;
        }
    }

    public Statement Prepare(string sql)
    {
        var bytes = Encoding.UTF8.GetBytes(sql);
        nint st;
        int rc;
        fixed (byte* p = bytes) rc = sqlite3_prepare_v2(_db, p, bytes.Length, out st, 0);
        if (rc != Ok) throw Error(rc);
        return new Statement(this, st);
    }

    public void Dispose()
    {
        if (_db != 0) sqlite3_close_v2(_db);
        _db = 0;
    }

    public readonly struct Row(nint st)
    {
        public bool IsNull(int i) => sqlite3_column_type(st, i) == 5;
        public long Long(int i) => sqlite3_column_int64(st, i);
        public int Int(int i) => (int)Long(i);
        public string Text(int i) => TextOrNull(i) ?? "";
        public string? TextOrNull(int i)
        {
            var p = sqlite3_column_text(st, i);
            return p == 0 ? null : Encoding.UTF8.GetString((byte*)p, sqlite3_column_bytes(st, i));
        }
        public byte[] Blob(int i)
        {
            var p = sqlite3_column_blob(st, i);
            int n = sqlite3_column_bytes(st, i);
            return p == 0 || n == 0 ? [] : new ReadOnlySpan<byte>((void*)p, n).ToArray();
        }
    }

    public sealed class Statement(Sqlite owner, nint handle) : IDisposable
    {
        internal nint Handle { get; private set; } = handle;

        public void Run(params object?[] args)
        {
            Bind(args);
            while (Step()) { }
            sqlite3_reset(Handle);
        }

        internal void Bind(object?[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                int rc = args[i] switch
                {
                    null => sqlite3_bind_null(Handle, i + 1),
                    string s => BindText(i + 1, s),
                    byte[] b => BindBlob(i + 1, b),
                    bool b => sqlite3_bind_int64(Handle, i + 1, b ? 1 : 0),
                    var o => sqlite3_bind_int64(Handle, i + 1, Convert.ToInt64(o)),
                };
                if (rc != Ok) throw owner.Error(rc);
            }
        }

        private int BindText(int i, string s)
        {
            var b = Encoding.UTF8.GetBytes(s + "\0");
            fixed (byte* p = b) return sqlite3_bind_text(Handle, i, p, b.Length - 1, Transient);
        }

        private int BindBlob(int i, byte[] b)
        {
            if (b.Length == 0) return sqlite3_bind_zeroblob(Handle, i, 0);
            fixed (byte* p = b) return sqlite3_bind_blob(Handle, i, p, b.Length, Transient);
        }

        internal bool Step()
        {
            int rc = sqlite3_step(Handle);
            if (rc == RowReady) return true;
            if (rc == Done) return false;
            var ex = owner.Error(rc);
            sqlite3_reset(Handle);
            throw ex;
        }

        public void Dispose()
        {
            if (Handle != 0) sqlite3_finalize(Handle);
            Handle = 0;
        }
    }

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] private static partial int sqlite3_open_v2(string file, out nint db, int flags, nint vfs);
    [LibraryImport(Lib)] private static partial int sqlite3_close_v2(nint db);
    [LibraryImport(Lib)] private static partial int sqlite3_busy_timeout(nint db, int ms);
    [LibraryImport(Lib)] private static partial nint sqlite3_errmsg(nint db);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] private static partial int sqlite3_exec(nint db, string sql, nint cb, nint arg, nint err);
    [LibraryImport(Lib)] private static partial int sqlite3_changes(nint db);
    [LibraryImport(Lib)] private static partial int sqlite3_prepare_v2(nint db, byte* sql, int n, out nint st, nint tail);
    [LibraryImport(Lib)] private static partial int sqlite3_step(nint st);
    [LibraryImport(Lib)] private static partial int sqlite3_reset(nint st);
    [LibraryImport(Lib)] private static partial int sqlite3_finalize(nint st);
    [LibraryImport(Lib)] private static partial int sqlite3_bind_null(nint st, int i);
    [LibraryImport(Lib)] private static partial int sqlite3_bind_int64(nint st, int i, long v);
    [LibraryImport(Lib)] private static partial int sqlite3_bind_text(nint st, int i, byte* v, int n, nint d);
    [LibraryImport(Lib)] private static partial int sqlite3_bind_blob(nint st, int i, byte* v, int n, nint d);
    [LibraryImport(Lib)] private static partial int sqlite3_bind_zeroblob(nint st, int i, int n);
    [LibraryImport(Lib)] private static partial int sqlite3_column_type(nint st, int i);
    [LibraryImport(Lib)] private static partial long sqlite3_column_int64(nint st, int i);
    [LibraryImport(Lib)] private static partial nint sqlite3_column_text(nint st, int i);
    [LibraryImport(Lib)] private static partial nint sqlite3_column_blob(nint st, int i);
    [LibraryImport(Lib)] private static partial int sqlite3_column_bytes(nint st, int i);
}
