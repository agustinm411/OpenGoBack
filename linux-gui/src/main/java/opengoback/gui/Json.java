// SPDX-License-Identifier: GPL-2.0-only
package opengoback.gui;

import java.util.ArrayList;
import java.util.Collection;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** Lector y escritor JSON mínimo: Map, List, String, Long, Double, Boolean y null. */
final class Json {
    private final String s;
    private int i;

    private Json(String s) { this.s = s; }

    static Object parse(String text) {
        Json j = new Json(text);
        Object v = j.value();
        j.space();
        if (j.i != text.length()) throw j.bad();
        return v;
    }

    private IllegalArgumentException bad() { return new IllegalArgumentException("JSON, posición " + i); }

    private void space() { while (i < s.length() && " \t\r\n".indexOf(s.charAt(i)) >= 0) i++; }

    private char peek() {
        space();
        if (i >= s.length()) throw bad();
        return s.charAt(i);
    }

    private boolean take(char c) {
        if (peek() != c) return false;
        i++;
        return true;
    }

    private void need(char c) { if (!take(c)) throw bad(); }

    private Object word(String w, Object v) {
        if (!s.startsWith(w, i)) throw bad();
        i += w.length();
        return v;
    }

    private Object value() {
        switch (peek()) {
            case '{': {
                i++;
                Map<String, Object> m = new LinkedHashMap<>();
                if (take('}')) return m;
                do {
                    if (peek() != '"') throw bad();
                    String k = string();
                    need(':');
                    m.put(k, value());
                } while (take(','));
                need('}');
                return m;
            }
            case '[': {
                i++;
                List<Object> l = new ArrayList<>();
                if (take(']')) return l;
                do l.add(value()); while (take(','));
                need(']');
                return l;
            }
            case '"': return string();
            case 't': return word("true", true);
            case 'f': return word("false", false);
            case 'n': return word("null", null);
            default: {
                int start = i;
                while (i < s.length() && "+-0123456789.eE".indexOf(s.charAt(i)) >= 0) i++;
                String n = s.substring(start, i);
                try {
                    if (n.indexOf('.') < 0 && n.indexOf('e') < 0 && n.indexOf('E') < 0) return Long.valueOf(n);
                    return Double.valueOf(n);
                } catch (NumberFormatException e) {
                    throw bad();
                }
            }
        }
    }

    private String string() {
        StringBuilder b = new StringBuilder();
        i++;
        while (true) {
            if (i >= s.length()) throw bad();
            char c = s.charAt(i++);
            if (c == '"') return b.toString();
            if (c != '\\') { b.append(c); continue; }
            if (i >= s.length()) throw bad();
            char e = s.charAt(i++);
            switch (e) {
                case 'n': b.append('\n'); break;
                case 't': b.append('\t'); break;
                case 'r': b.append('\r'); break;
                case 'b': b.append('\b'); break;
                case 'f': b.append('\f'); break;
                case 'u':
                    if (i + 4 > s.length()) throw bad();
                    b.append((char) Integer.parseInt(s.substring(i, i + 4), 16));
                    i += 4;
                    break;
                default: b.append(e);
            }
        }
    }

    static String write(Object o) {
        StringBuilder b = new StringBuilder();
        write(o, b);
        return b.toString();
    }

    private static void write(Object o, StringBuilder b) {
        if (o instanceof Map<?, ?> m) {
            b.append('{');
            String sep = "";
            for (Map.Entry<?, ?> e : m.entrySet()) {
                b.append(sep);
                write(e.getKey().toString(), b);
                b.append(':');
                write(e.getValue(), b);
                sep = ",";
            }
            b.append('}');
        } else if (o instanceof Collection<?> l) {
            b.append('[');
            String sep = "";
            for (Object x : l) { b.append(sep); write(x, b); sep = ","; }
            b.append(']');
        } else if (o instanceof String t) {
            b.append('"');
            for (char c : t.toCharArray()) {
                if (c == '"' || c == '\\') b.append('\\').append(c);
                else if (c < 0x20 || c > 0x7e) b.append(String.format("\\u%04x", (int) c));
                else b.append(c);
            }
            b.append('"');
        } else {
            b.append(o);
        }
    }
}
