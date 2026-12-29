// SPDX-License-Identifier: GPL-2.0-only
using System.Text;
using System.Text.RegularExpressions;

namespace OpenGoBack.Core;

public static class PathRules
{
    private static readonly bool Win = OperatingSystem.IsWindows();
    public static readonly char Sep = Path.DirectorySeparatorChar;
    public static StringComparer Comparer => Win ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static StringComparison Cmp => Win ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static string Normalize(string p)
    {
        if (!Path.IsPathFullyQualified(p)) throw new OgbException("notAbsolute", p);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
    }

    public static bool Same(string a, string b) => string.Equals(a, b, Cmp);

    /// <summary>path es dir o está dentro de dir.</summary>
    public static bool IsUnder(string path, string dir) =>
        Same(path, dir) || path.StartsWith(dir.EndsWith(Sep) ? dir : dir + Sep, Cmp);

    public static string Join(string dir, string name) => dir.EndsWith(Sep) ? dir + name : dir + Sep + name;

    public static string Parent(string p) => Path.GetDirectoryName(p) ?? "";

    public static string Name(string p) => Path.GetFileName(p) is { Length: > 0 } n ? n : p;

    public static int Depth(string p) => p.Count(c => c == Sep);
}

/// <summary>
/// Exclusiones. Con separador: ruta completa (admite * y ?), incluye todo lo que contiene.
/// Sin separador: nombre de archivo o carpeta en cualquier nivel.
/// </summary>
public sealed class Excluder
{
    private readonly List<Regex> _full = [], _name = [];

    public Excluder(IEnumerable<string> patterns)
    {
        foreach (var p in patterns)
        {
            bool full = p.Contains(PathRules.Sep);
            var t = full && p.Length > 1 ? p.TrimEnd(PathRules.Sep) : p;
            var notSep = "[^" + Regex.Escape(PathRules.Sep.ToString()).Replace("]", "\\]") + "]";
            var sb = new StringBuilder("^");
            foreach (var c in t) sb.Append(c switch { '*' => notSep + "*", '?' => notSep, _ => Regex.Escape(c.ToString()) });
            sb.Append('$');
            var o = RegexOptions.CultureInvariant | RegexOptions.Singleline;
            if (OperatingSystem.IsWindows()) o |= RegexOptions.IgnoreCase;
            (full ? _full : _name).Add(new Regex(sb.ToString(), o));
        }
    }

    /// <summary>Evalúa solo esta ruta; quien recorre el árbol poda las carpetas excluidas.</summary>
    public bool Matches(string path)
    {
        foreach (var r in _full) if (r.IsMatch(path)) return true;
        if (_name.Count == 0) return false;
        var n = PathRules.Name(path);
        foreach (var r in _name) if (r.IsMatch(n)) return true;
        return false;
    }

    /// <summary>Evalúa la ruta y todas sus carpetas superiores.</summary>
    public bool MatchesTree(string path)
    {
        for (var p = path; p.Length > 0; p = PathRules.Parent(p)) if (Matches(p)) return true;
        return false;
    }
}

/// <summary>Traduce rutas guardadas a rutas reales (raíz montada en recuperación o copia VSS).</summary>
public sealed class PathMap
{
    private readonly List<(string Stored, string Live)> _maps = [];
    public static readonly PathMap Identity = new();

    public PathMap Add(string stored, string live) { _maps.Add((stored, live)); return this; }

    public string Live(string stored)
    {
        foreach (var (s, l) in _maps)
            if (PathRules.IsUnder(stored, s))
            {
                var rest = stored[s.Length..].TrimStart(PathRules.Sep);
                return rest.Length == 0 ? l : PathRules.Join(l, rest);
            }
        return stored;
    }
}
