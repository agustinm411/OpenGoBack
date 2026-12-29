// SPDX-License-Identifier: GPL-2.0-only
package opengoback.gui;

import java.io.IOException;
import java.io.InputStream;
import java.io.UncheckedIOException;
import java.nio.charset.StandardCharsets;
import java.time.Instant;
import java.time.LocalDateTime;
import java.time.ZoneId;
import java.time.ZoneOffset;
import java.time.format.DateTimeFormatter;
import java.util.List;
import java.util.Locale;

/** Textos compartidos con el núcleo (carpeta i18n/ del repositorio). */
final class I18n {
    static final List<String> LANGUAGES = List.of("es", "en", "pt");
    static String current = "es";
    private static Data texts = load("es");

    private I18n() { }

    static void use(String language) {
        String l = "auto".equals(language) ? Locale.getDefault().getLanguage() : language;
        if (!LANGUAGES.contains(l)) l = "en";
        texts = load(l);
        current = l;
    }

    private static Data load(String l) {
        try (InputStream in = I18n.class.getResourceAsStream("/i18n/" + l + ".json")) {
            return Data.of(Json.parse(new String(in.readAllBytes(), StandardCharsets.UTF_8)));
        } catch (IOException e) {
            throw new UncheckedIOException(e);
        }
    }

    static String t(String key, Object... args) {
        String s = texts.map().containsKey(key) ? texts.str(key) : key;
        for (int i = 0; i < args.length; i++) s = s.replace("{" + i + "}", String.valueOf(args[i]));
        return s;
    }

    static String size(long b) {
        String[] u = {"B", "KB", "MB", "GB", "TB"};
        double v = b;
        int i = 0;
        while (v >= 1024 && i < u.length - 1) { v /= 1024; i++; }
        String s = String.format(Locale.ROOT, i == 0 ? "%.0f" : "%.1f", v);
        return ("en".equals(current) ? s : s.replace('.', ',')) + " " + u[i];
    }

    /** Convierte la fecha UTC del núcleo a la hora local. */
    static String date(String iso) {
        if (iso.isEmpty()) return "";
        Instant t = iso.endsWith("Z") ? Instant.parse(iso) : LocalDateTime.parse(iso).toInstant(ZoneOffset.UTC);
        String f = "en".equals(current) ? "yyyy-MM-dd HH:mm" : "dd-MM-yyyy HH:mm";
        return DateTimeFormatter.ofPattern(f).withZone(ZoneId.systemDefault()).format(t);
    }
}
