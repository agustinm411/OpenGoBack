// SPDX-License-Identifier: GPL-2.0-only
package opengoback.gui;

import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStreamReader;
import java.io.Writer;
import java.nio.charset.StandardCharsets;
import java.util.List;
import java.util.Map;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.atomic.AtomicLong;
import java.util.function.Consumer;

/** Comunicación con el núcleo («opengoback serve»): una línea JSON por mensaje. */
final class Engine implements AutoCloseable {
    static final class EngineException extends RuntimeException {
        final String code;
        EngineException(String code, String message) { super(message); this.code = code; }
    }

    private record Call(CompletableFuture<Object> result, Consumer<Data> progress) { }

    private final Process process;
    private final Writer out;
    private final AtomicLong ids = new AtomicLong();
    private final Map<Long, Call> calls = new ConcurrentHashMap<>();
    private volatile String lastError = "";
    private volatile boolean closed;

    Engine(List<String> command) throws IOException {
        process = new ProcessBuilder(command).start();
        out = process.outputWriter(StandardCharsets.UTF_8);
        thread(this::readOutput);
        thread(this::readErrors);
    }

    private static void thread(Runnable r) {
        Thread t = new Thread(r, "opengoback");
        t.setDaemon(true);
        t.start();
    }

    private void readErrors() {
        try (BufferedReader r = new BufferedReader(new InputStreamReader(process.getErrorStream(), StandardCharsets.UTF_8))) {
            for (String l; (l = r.readLine()) != null; ) if (!l.isBlank()) lastError = l;
        } catch (IOException e) {
            lastError = e.getMessage();
        }
    }

    private void readOutput() {
        try (BufferedReader r = new BufferedReader(new InputStreamReader(process.getInputStream(), StandardCharsets.UTF_8))) {
            for (String l; (l = r.readLine()) != null; ) receive(Data.of(Json.parse(l)));
        } catch (IOException | IllegalArgumentException e) {
            lastError = e.getMessage();
        }
        closed = true;
        failAll();
    }

    private void failAll() {
        for (Long id : calls.keySet()) {
            Call c = calls.remove(id);
            if (c != null) c.result.completeExceptionally(new EngineException("engine", I18n.t("err.engine", lastError)));
        }
    }

    private void receive(Data m) {
        long id = m.num("id");
        if (m.map().containsKey("progress")) {
            Call c = calls.get(id);
            if (c != null && c.progress != null) c.progress.accept(Data.of(m.map().get("progress")));
            return;
        }
        Call c = calls.remove(id);
        if (c == null) return;
        if (m.map().containsKey("error")) {
            Data e = Data.of(m.map().get("error"));
            c.result.completeExceptionally(new EngineException(e.str("code"), e.str("message")));
        } else {
            c.result.complete(m.map().get("result"));
        }
    }

    record Request(long id, CompletableFuture<Object> result) { }

    Request call(String method, Map<String, ?> params, Consumer<Data> progress) {
        long id = ids.incrementAndGet();
        CompletableFuture<Object> f = new CompletableFuture<>();
        calls.put(id, new Call(f, progress));
        try {
            String line = Json.write(Map.of("id", id, "method", method, "params", params)) + "\n";
            synchronized (out) {
                out.write(line);
                out.flush();
            }
        } catch (IOException e) {
            closed = true;
        }
        if (closed) {
            // Deja llegar la causa por la salida de errores antes de informar.
            CompletableFuture.runAsync(() -> {
                try { process.waitFor(); Thread.sleep(100); } catch (InterruptedException e) { Thread.currentThread().interrupt(); }
                failAll();
            });
        }
        return new Request(id, f);
    }

    void cancel(long id) { call("cancel", Map.of("id", id), null); }

    @Override public void close() {
        try { out.close(); } catch (IOException e) { /* el núcleo ya terminó */ }
    }
}
