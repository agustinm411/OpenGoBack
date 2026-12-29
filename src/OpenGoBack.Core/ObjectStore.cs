// SPDX-License-Identifier: GPL-2.0-only
using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;
using OpenGoBack.Core.Platform;

namespace OpenGoBack.Core;

/// <summary>
/// Almacén direccionado por contenido. Cada bloque (hasta 4 MiB) se guarda una sola vez,
/// comprimido, en un archivo de solo lectura cuyo nombre es su SHA-256.
/// </summary>
public sealed class ObjectStore(string root, Sqlite db, IPlatform platform)
{
    public const int ChunkSize = 4 * 1024 * 1024, HashSize = 32;
    private readonly Dictionary<string, (long Size, long Stored)> _pending = [];

    public long PendingBytes => _pending.Values.Sum(v => v.Stored);

    private string FileOf(string hex) => Path.Combine(root, hex[..2], hex[2..]);

    /// <summary>Guarda un flujo y devuelve los hashes de sus bloques, concatenados.</summary>
    public (byte[] Content, long Added) Put(Stream input, CancellationToken ct)
    {
        var buf = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            using var hashes = new MemoryStream();
            long added = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                int n = input.ReadAtLeast(buf.AsSpan(0, ChunkSize), ChunkSize, false);
                if (n == 0) break;
                var hash = SHA256.HashData(buf.AsSpan(0, n));
                hashes.Write(hash);
                added += PutChunk(hash, buf.AsSpan(0, n));
                if (n < ChunkSize) break;
            }
            return (hashes.ToArray(), added);
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
    }

    private long PutChunk(byte[] hash, ReadOnlySpan<byte> data)
    {
        var hex = Convert.ToHexStringLower(hash);
        if (_pending.ContainsKey(hex) || db.Scalar("SELECT 1 FROM objects WHERE hash=?", hash) == 1) return 0;

        using var ms = new MemoryStream();
        ms.WriteByte(1);
        using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true)) z.Write(data);
        bool raw = ms.Length > data.Length;

        var file = FileOf(hex);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        DeleteReadOnly(tmp);
        DeleteReadOnly(file); // resto de una captura interrumpida
        long stored;
        using (var o = platform.CreateTemp(tmp))
        {
            if (raw) { o.WriteByte(0); o.Write(data); stored = data.Length + 1; }
            else { ms.Position = 0; ms.CopyTo(o); stored = ms.Length; }
            if (OperatingSystem.IsWindows()) ((FileStream)o).Flush(true); // en Linux basta un syncfs al final
        }
        File.SetAttributes(tmp, FileAttributes.ReadOnly);
        File.Move(tmp, file);
        _pending[hex] = (data.Length, stored);
        return stored;
    }

    /// <summary>Registra los bloques nuevos. Se llama dentro de la transacción de la instantánea.</summary>
    public void CommitPending()
    {
        using var st = db.Prepare("INSERT OR IGNORE INTO objects(hash,size,stored) VALUES(?,?,?)");
        foreach (var (hex, v) in _pending) st.Run(Convert.FromHexString(hex), v.Size, v.Stored);
    }

    public void ClearPending() => _pending.Clear();

    public void DiscardPending()
    {
        foreach (var hex in _pending.Keys) DeleteReadOnly(FileOf(hex));
        _pending.Clear();
    }

    public byte[] ReadChunk(ReadOnlySpan<byte> hash)
    {
        var hex = Convert.ToHexStringLower(hash);
        byte[] data;
        try
        {
            using var f = File.OpenRead(FileOf(hex));
            int mode = f.ReadByte();
            using var ms = new MemoryStream();
            if (mode == 1) { using var z = new ZLibStream(f, CompressionMode.Decompress); z.CopyTo(ms); }
            else f.CopyTo(ms);
            data = ms.ToArray();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new OgbException("damaged", hex[..12]);
        }
        if (!SHA256.HashData(data).AsSpan().SequenceEqual(hash)) throw new OgbException("damaged", hex[..12]);
        return data;
    }

    public void CopyTo(byte[] content, Stream output, CancellationToken ct)
    {
        for (int i = 0; i < content.Length; i += HashSize)
        {
            ct.ThrowIfCancellationRequested();
            output.Write(ReadChunk(content.AsSpan(i, HashSize)));
        }
    }

    /// <summary>Compara un archivo real con el contenido guardado, sin extraerlo.</summary>
    public static bool Matches(Stream live, byte[] content, CancellationToken ct)
    {
        var buf = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            for (int i = 0; ; i += HashSize)
            {
                ct.ThrowIfCancellationRequested();
                int n = live.ReadAtLeast(buf.AsSpan(0, ChunkSize), ChunkSize, false);
                if (n == 0) return i >= content.Length;
                if (i >= content.Length || !SHA256.HashData(buf.AsSpan(0, n)).AsSpan().SequenceEqual(content.AsSpan(i, HashSize))) return false;
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
    }

    /// <summary>Elimina bloques que ninguna versión usa. Devuelve los bytes liberados.</summary>
    public long Collect()
    {
        var live = new HashSet<string>();
        foreach (var c in db.Query("SELECT DISTINCT content FROM versions WHERE length(content)>0", r => r.Blob(0)))
            for (int i = 0; i < c.Length; i += HashSize) live.Add(Convert.ToHexString(c, i, HashSize));
        var dead = db.Query("SELECT hash,stored FROM objects", r => (Hash: r.Blob(0), Stored: r.Long(1)))
            .Where(o => !live.Contains(Convert.ToHexString(o.Hash))).ToList();
        db.Transaction(() =>
        {
            using var st = db.Prepare("DELETE FROM objects WHERE hash=?");
            foreach (var o in dead) st.Run(o.Hash);
        });
        foreach (var o in dead) DeleteReadOnly(FileOf(Convert.ToHexStringLower(o.Hash)));
        return dead.Sum(o => o.Stored);
    }

    /// <summary>Archivos del almacén que no están registrados (restos de cortes de energía).</summary>
    public int SweepOrphans()
    {
        var known = db.Query("SELECT hash FROM objects", r => Convert.ToHexStringLower(r.Blob(0))).ToHashSet();
        int n = 0;
        foreach (var d in Directory.EnumerateDirectories(root))
            foreach (var f in Directory.GetFiles(d))
                if (!known.Contains(Path.GetFileName(d) + Path.GetFileName(f))) { DeleteReadOnly(f); n++; }
        return n;
    }

    private static void DeleteReadOnly(string f)
    {
        if (!File.Exists(f)) return;
        if (OperatingSystem.IsWindows()) File.SetAttributes(f, FileAttributes.Normal);
        File.Delete(f);
    }
}
