// SPDX-License-Identifier: GPL-2.0-only
package opengoback.gui;

import static opengoback.gui.I18n.t;

import java.awt.BorderLayout;
import java.awt.Dimension;
import java.awt.event.InputEvent;
import java.awt.event.KeyEvent;
import java.awt.event.WindowAdapter;
import java.awt.event.WindowEvent;
import java.util.List;
import java.util.Map;
import javax.swing.BorderFactory;
import javax.swing.ImageIcon;
import javax.swing.JFrame;
import javax.swing.JLabel;
import javax.swing.JMenu;
import javax.swing.JMenuBar;
import javax.swing.JTabbedPane;
import javax.swing.KeyStroke;

final class MainFrame extends JFrame {
    Data status = new Data(Map.of());
    private List<Data> points = List.of();
    private final JTabbedPane tabs = new JTabbedPane();
    private final JLabel bar = new JLabel(t("ready"));
    private final PointsPanel pointsPanel = new PointsPanel(this);
    private final FilesPanel files = new FilesPanel(this);
    private final LogPanel log = new LogPanel(this);
    private final SettingsPanel settings = new SettingsPanel(this);

    MainFrame(Data config, boolean system) {
        super("OpenGoBack");
        setIconImage(new ImageIcon(MainFrame.class.getResource("/opengoback.png")).getImage());
        tabs.addTab(t("tab.points"), pointsPanel);
        tabs.addTab(t("tab.files"), files);
        tabs.addTab(t("tab.log"), log);
        tabs.addTab(t("tab.settings"), settings);
        tabs.addChangeListener(e -> { if (tabs.getSelectedComponent() == log) log.load(); });
        bar.setBorder(BorderFactory.createEmptyBorder(4, 12, 6, 12));
        add(tabs, BorderLayout.CENTER);
        add(bar, BorderLayout.SOUTH);
        setJMenuBar(menus(system));
        settings.show(config);

        setDefaultCloseOperation(EXIT_ON_CLOSE);
        addWindowListener(new WindowAdapter() {
            @Override public void windowClosing(WindowEvent e) { Ui.engine.close(); }
            @Override public void windowOpened(WindowEvent e) { pointsPanel.table.requestFocusInWindow(); }
        });
        setMinimumSize(new Dimension(640, 480));
        setSize(960, 640);
        setLocationRelativeTo(null);
    }

    private JMenuBar menus(boolean system) {
        JMenu file = Ui.menu("menu.file"), tools = Ui.menu("menu.tools"), help = Ui.menu("menu.help");
        file.add(Ui.item("points.create", KeyStroke.getKeyStroke(KeyEvent.VK_N, InputEvent.CTRL_DOWN_MASK), pointsPanel::create));
        file.add(Ui.item("menu.refresh", KeyStroke.getKeyStroke(KeyEvent.VK_F5, 0), () -> { refresh(); if (tabs.getSelectedComponent() == log) log.load(); }));
        if (!system) file.add(Ui.item("menu.system", null, () -> App.relaunchAsSystem(this)));
        file.addSeparator();
        file.add(Ui.item("menu.exit", KeyStroke.getKeyStroke(KeyEvent.VK_Q, InputEvent.CTRL_DOWN_MASK), () -> { Ui.engine.close(); System.exit(0); }));
        tools.add(Ui.item("menu.verify", null, this::verify));
        tools.add(Ui.item("menu.prune", null, () -> Ui.run(this, t("menu.prune"), "prune", Map.of(), r -> {
            refresh();
            Ui.info(this, t("points.deleted", Data.of(r).num("snapshots"), I18n.size(Data.of(r).num("freedBytes"))));
        })));
        tools.addSeparator();
        tools.add(Ui.item("menu.bootInstall", null, () -> {
            if (Ui.ask(this, t("boot.installAsk"), "ok")) Ui.run(this, t("menu.bootInstall"), "boot.install", Map.of(), r -> { refresh(); Ui.info(this, t("boot.installed")); });
        }));
        tools.add(Ui.item("menu.bootCancel", null, () -> Ui.quick(this, "boot.cancel", Map.of(), r -> refresh())));
        help.add(Ui.item("menu.manual", KeyStroke.getKeyStroke(KeyEvent.VK_F1, 0), () -> App.openManual(this)));
        help.add(Ui.item("menu.about", null, () -> Ui.info(this, t("about.text", status.str("version"), status.str("dataDir")))));
        JMenuBar b = new JMenuBar();
        b.add(file);
        b.add(tools);
        b.add(help);
        return b;
    }

    void refresh() {
        Ui.quick(this, "status", Map.of(), s -> Ui.quick(this, "snapshots.list", Map.of(), l -> {
            status = Data.of(s);
            points = Data.list(l);
            setTitle("OpenGoBack" + (status.bool("elevated") ? " (root)" : ""));
            pointsPanel.show(status, points);
            files.setPoints(points);
        }));
    }

    void browse(long id) {
        tabs.setSelectedComponent(files);
        files.browse(id);
    }

    List<String> pointRoots(long id) {
        return points.stream().filter(p -> p.num("id") == id).findFirst().map(p -> p.strings("roots")).orElse(List.of());
    }

    void say(String text) { bar.setText(text); }

    private void verify() {
        Ui.run(this, t("menu.verify"), "verify", Map.of(), r -> {
            Data d = Data.of(r);
            int bad = d.strings("damaged").size();
            if (bad == 0) Ui.info(this, t("verify.ok", d.num("objects"), I18n.size(d.num("bytes"))));
            else Ui.error(this, t("verify.bad", bad) + "\n" + String.join("\n", d.strings("affectedFiles")));
        });
    }
}
