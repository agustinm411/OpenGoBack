// SPDX-License-Identifier: GPL-2.0-only
package opengoback.gui;

import java.util.ArrayList;
import java.util.List;
import java.util.Map;

/** Acceso cómodo a un objeto JSON recibido del núcleo. */
record Data(Map<String, Object> map) {
    @SuppressWarnings("unchecked")
    static Data of(Object o) { return new Data((Map<String, Object>) o); }

    static List<Data> list(Object o) {
        List<Data> l = new ArrayList<>();
        for (Object x : (List<?>) o) l.add(of(x));
        return l;
    }

    String str(String k) { Object v = map.get(k); return v == null ? "" : v.toString(); }
    long num(String k) { return map.get(k) instanceof Number n ? n.longValue() : 0; }
    boolean bool(String k) { return Boolean.TRUE.equals(map.get(k)); }
    List<Data> items(String k) { return list(map.get(k)); }

    List<String> strings(String k) {
        List<String> l = new ArrayList<>();
        for (Object x : (List<?>) map.get(k)) l.add(String.valueOf(x));
        return l;
    }
}
