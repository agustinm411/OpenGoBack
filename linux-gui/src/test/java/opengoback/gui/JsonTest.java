// SPDX-License-Identifier: GPL-2.0-only
package opengoback.gui;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertThrows;

import java.util.Arrays;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import org.junit.jupiter.api.Test;

class JsonTest {
    @Test void roundTrip() {
        Map<String, Object> m = new LinkedHashMap<>();
        m.put("a", 9007199254740993L);
        m.put("b", Arrays.asList("ñ \"x\"\n\\", 1.5, true, null, List.of()));
        assertEquals(m, Json.parse(Json.write(m)));
        assertFalse(Json.write(m).contains("\n"));
    }

    @Test void escapes() { assertEquals("á/\uD83D\uDE00", Json.parse(" \"\\u00e1\\/\\uD83D\\uDE00\" ")); }

    @Test void rejectsBadInput() {
        for (String s : new String[] {"", "{", "[1,]", "{\"a\" 1}", "\"x", "1 2", "nul", "{a:1}"})
            assertThrows(IllegalArgumentException.class, () -> Json.parse(s), s);
    }

    @Test void dates() {
        I18n.use("es");
        assertEquals("", I18n.date(""));
        assertEquals(16, I18n.date("2026-01-02T03:04:05.678").length());
        assertEquals(I18n.date("2026-01-02T03:04:05Z"), I18n.date("2026-01-02T03:04:05"));
        assertEquals("1,5 KB", I18n.size(1536));
    }
}
