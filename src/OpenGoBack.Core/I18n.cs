// SPDX-License-Identifier: GPL-2.0-only
using System.Globalization;
using System.Text.Json;

namespace OpenGoBack.Core;

/// <summary>Textos compartidos por el núcleo y las dos interfaces (carpeta i18n/).</summary>
public static class I18n
{
    public static readonly string[] Languages = ["es", "en", "pt"];
    private static Dictionary<string, string> _texts = Load("es");
    public static string Current { get; private set; } = "es";

    public static void Use(string language)
    {
        if (language == "auto") language = Detect();
        if (!Languages.Contains(language)) language = "en";
        _texts = Load(language);
        Current = language;
    }

    private static string Detect()
    {
        // En Linux el núcleo usa globalización invariante: se lee el entorno.
        foreach (var v in new[] { "LC_ALL", "LC_MESSAGES", "LANG" })
            if (Environment.GetEnvironmentVariable(v) is { Length: >= 2 } s) return s[..2].ToLowerInvariant();
        var c = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return c == "iv" ? "es" : c;
    }

    public static Dictionary<string, string> Load(string language)
    {
        using var s = typeof(I18n).Assembly.GetManifestResourceStream($"i18n.{language}.json")
            ?? throw new InvalidOperationException("i18n: " + language);
        return JsonSerializer.Deserialize(s, OgbJson.Default.DictionaryStringString)!;
    }

    public static string T(string key, params object[] args)
    {
        if (!_texts.TryGetValue(key, out var t)) return key + (args.Length > 0 ? ": " + string.Join(", ", args) : "");
        for (int i = 0; i < args.Length; i++) t = t.Replace("{" + i + "}", Convert.ToString(args[i], CultureInfo.InvariantCulture));
        return t;
    }

    public static string Size(long b)
    {
        string[] u = ["B", "KB", "MB", "GB", "TB"];
        double v = b;
        int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        var s = v.ToString(i == 0 ? "0" : "0.0", CultureInfo.InvariantCulture);
        return (Current == "en" ? s : s.Replace('.', ',')) + " " + u[i];
    }

    public static string Date(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString(Current == "en" ? "yyyy-MM-dd HH:mm" : "dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture);
}
