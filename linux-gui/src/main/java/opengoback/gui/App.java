// SPDX-License-Identifier: GPL-2.0-only
package opengoback.gui;

import static opengoback.gui.I18n.t;

import java.awt.Component;
import java.awt.Desktop;
import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import javax.swing.SwingUtilities;
import javax.swing.UIManager;
import javax.swing.UnsupportedLookAndFeelException;

/**
 * Interfaz de OpenGoBack para Linux.
 * Opciones: --system administra todo el equipo (pide contraseña con pkexec); --data CARPETA usa otros datos.
 */
public final class App {
    private App() { }

    private static String coreCommand() {
        String c = System.getProperty("opengoback.core");
        return c != null ? c : "/usr/lib/opengoback/opengoback";
    }

    public static void main(String[] args) {
        boolean system = false;
        String data = null;
        for (int i = 0; i < args.length; i++) {
            if (args[i].equals("--system")) system = true;
            else if (args[i].equals("--data") && i + 1 < args.length) data = args[++i];
        }
        I18n.use("auto");
        lookAndFeel();
        List<String> cmd = new ArrayList<>();
        if (system && !"root".equals(System.getProperty("user.name"))) cmd.add("pkexec");
        cmd.add(coreCommand());
        if (data != null) { cmd.add("--data"); cmd.add(data); }
        cmd.add("serve");
        try {
            Ui.engine = new Engine(cmd);
            Data config = Data.of(Ui.engine.call("config.get", Map.of(), null).result().join());
            I18n.use(config.str("language"));
            Ui.engine.call("language", Map.of("language", I18n.current), null).result().join();
            boolean sys = system;
            SwingUtilities.invokeLater(() -> {
                MainFrame f = new MainFrame(config, sys);
                f.setVisible(true);
                f.refresh();
            });
        } catch (IOException | RuntimeException e) {
            Throwable c = e.getCause() == null ? e : e.getCause();
            SwingUtilities.invokeLater(() -> {
                Ui.error(null, c instanceof Engine.EngineException ? c.getMessage() : t("err.engine", c.getMessage()));
                System.exit(1);
            });
        }
    }

    private static void lookAndFeel() {
        // GTK respeta el alto contraste y el tamaño de letra del escritorio, aunque Java no reconozca el entorno.
        for (String c : new String[] {"com.sun.java.swing.plaf.gtk.GTKLookAndFeel", UIManager.getSystemLookAndFeelClassName()}) {
            try {
                UIManager.setLookAndFeel(c);
                return;
            } catch (ReflectiveOperationException | UnsupportedLookAndFeelException e) {
                System.err.println(e.getMessage()); // se prueba la siguiente; al final queda la apariencia básica
            }
        }
    }

    static void relaunchAsSystem(Component parent) {
        try {
            Path jar = Path.of(App.class.getProtectionDomain().getCodeSource().getLocation().toURI());
            new ProcessBuilder(Path.of(System.getProperty("java.home"), "bin", "java").toString(),
                "-Dopengoback.core=" + coreCommand(), "-cp", jar.toString(), "opengoback.gui.App", "--system").inheritIO().start();
            Ui.engine.close();
            System.exit(0);
        } catch (IOException | java.net.URISyntaxException e) {
            Ui.error(parent, e.getMessage());
        }
    }

    static void openManual(Component parent) {
        Path p = Path.of("/usr/share/doc/opengoback/manual." + (I18n.current.equals("es") ? "es" : "en") + ".html");
        try {
            if (Files.exists(p)) Desktop.getDesktop().browse(p.toUri());
            else Ui.info(parent, "https://github.com/agustinm411/OpenGoBack/tree/main/docs");
        } catch (IOException | UnsupportedOperationException e) {
            Ui.info(parent, p.toString());
        }
    }
}
