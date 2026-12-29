// SPDX-License-Identifier: GPL-2.0-only
package opengoback.gui;

import static opengoback.gui.I18n.t;

import java.awt.BorderLayout;
import java.awt.Dimension;
import java.awt.GridBagConstraints;
import java.awt.GridBagLayout;
import java.awt.Insets;
import java.awt.Rectangle;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import javax.swing.DefaultListModel;
import javax.swing.JCheckBox;
import javax.swing.JComboBox;
import javax.swing.JComponent;
import javax.swing.JFileChooser;
import javax.swing.JList;
import javax.swing.JPanel;
import javax.swing.JScrollPane;
import javax.swing.JTextArea;
import javax.swing.JTextField;
import javax.swing.Scrollable;

/** Configuración del punto de datos en uso. */
final class SettingsPanel extends JPanel {
    private static final List<String> MODES = List.of("off", "interval", "daily");
    private static final List<String> LANGS = List.of("auto", "es", "en", "pt");

    private final MainFrame main;
    private final DefaultListModel<String> roots = new DefaultListModel<>();
    private final JList<String> rootList = new JList<>(roots);
    private final JTextArea exclusions = new JTextArea(7, 40);
    private final JComboBox<String> schedule = new JComboBox<>(new String[] {t("set.off"), t("set.interval"), t("set.daily")});
    private final JComboBox<String> language = new JComboBox<>(new String[] {t("set.langAuto"), "Español", "English", "Português"});
    private final JTextField minutes = new JTextField(8), time = new JTextField(8), keepLast = new JTextField(8), keepDays = new JTextField(8), maxMb = new JTextField(8);
    private final JCheckBox onStart = Ui.check("set.onStart", false), monitor = Ui.check("set.monitor", true);
    private Data config;

    /** Formulario que se ajusta al ancho y solo se desplaza en vertical. */
    private static final class Form extends JPanel implements Scrollable {
        private int y;
        Form() { super(new GridBagLayout()); }

        void line(JComponent label, JComponent field) {
            if (label == null) { wide(field, false); return; }
            GridBagConstraints c = at(0, 1);
            add(label, c);
            c = at(1, 1);
            add(field, c);
            y++;
        }

        void wide(JComponent field, boolean fill) {
            GridBagConstraints c = at(0, 2);
            if (fill) c.fill = GridBagConstraints.HORIZONTAL;
            c.weightx = 1;
            add(field, c);
            y++;
        }

        private GridBagConstraints at(int x, int w) {
            GridBagConstraints c = new GridBagConstraints();
            c.gridx = x;
            c.gridy = y;
            c.gridwidth = w;
            c.anchor = GridBagConstraints.LINE_START;
            c.insets = new Insets(4, 0, 4, 12);
            return c;
        }

        @Override public Dimension getPreferredScrollableViewportSize() { return getPreferredSize(); }
        @Override public int getScrollableUnitIncrement(Rectangle r, int o, int d) { return 24; }
        @Override public int getScrollableBlockIncrement(Rectangle r, int o, int d) { return r.height; }
        @Override public boolean getScrollableTracksViewportWidth() { return true; }
        @Override public boolean getScrollableTracksViewportHeight() { return false; }
    }

    SettingsPanel(MainFrame main) {
        super(new BorderLayout());
        this.main = main;
        rootList.setVisibleRowCount(5);
        Ui.tabLeaves(exclusions);
        schedule.addActionListener(e -> enableFields());

        Form f = new Form();
        f.wide(Ui.label("set.roots", rootList), false);
        f.wide(Ui.scroll(rootList), true);
        f.wide(Ui.row(Ui.button("set.add", this::addRoot), Ui.button("set.remove", this::removeRoots), Ui.button("set.whole", () -> { roots.clear(); roots.addElement("/"); })), true);
        f.wide(Ui.label("set.exclusions", exclusions), false);
        f.wide(Ui.scroll(exclusions), true);
        f.line(Ui.label("set.schedule", schedule), schedule);
        f.line(Ui.label("set.minutes", minutes), minutes);
        f.line(Ui.label("set.time", time), time);
        f.wide(onStart, false);
        f.wide(monitor, false);
        f.line(Ui.label("set.keepLast", keepLast), keepLast);
        f.line(Ui.label("set.keepDays", keepDays), keepDays);
        f.line(Ui.label("set.maxMb", maxMb), maxMb);
        f.line(Ui.label("set.language", language), language);

        JScrollPane sp = new JScrollPane(f);
        sp.setBorder(null);
        // El control que recibe el foco siempre queda a la vista.
        java.awt.KeyboardFocusManager.getCurrentKeyboardFocusManager().addPropertyChangeListener("focusOwner", e -> {
            if (e.getNewValue() instanceof JComponent c && c != f && javax.swing.SwingUtilities.isDescendingFrom(c, f))
                f.scrollRectToVisible(javax.swing.SwingUtilities.convertRectangle(c.getParent(), c.getBounds(), f));
        });
        JPanel p = Ui.page();
        p.add(sp, BorderLayout.CENTER);
        p.add(Ui.row(Ui.button("set.save", this::save)), BorderLayout.SOUTH);
        add(p);
    }

    private void enableFields() {
        String m = MODES.get(schedule.getSelectedIndex());
        minutes.setEnabled(m.equals("interval"));
        time.setEnabled(m.equals("daily"));
        onStart.setEnabled(!m.equals("off"));
    }

    void show(Data c) {
        config = c;
        roots.clear();
        c.strings("roots").forEach(roots::addElement);
        if (!roots.isEmpty()) rootList.setSelectedIndex(0);
        exclusions.setText(String.join("\n", c.strings("exclusions")));
        exclusions.setCaretPosition(0);
        schedule.setSelectedIndex(Math.max(0, MODES.indexOf(c.str("schedule"))));
        language.setSelectedIndex(Math.max(0, LANGS.indexOf(c.str("language"))));
        minutes.setText(c.str("intervalMinutes"));
        time.setText(c.str("dailyTime"));
        onStart.setSelected(c.bool("snapshotOnStart"));
        monitor.setSelected(c.bool("monitor"));
        keepLast.setText(c.str("keepLast"));
        keepDays.setText(c.str("keepDays"));
        maxMb.setText(c.str("maxStoreMb"));
        enableFields();
    }

    private void addRoot() {
        JFileChooser c = new JFileChooser();
        c.setFileSelectionMode(JFileChooser.DIRECTORIES_ONLY);
        c.setMultiSelectionEnabled(true);
        if (c.showDialog(main, t("ok")) != JFileChooser.APPROVE_OPTION) return;
        for (java.io.File x : c.getSelectedFiles()) if (!roots.contains(x.getAbsolutePath())) roots.addElement(x.getAbsolutePath());
        rootList.setSelectedIndex(roots.size() - 1);
    }

    private void removeRoots() {
        for (String s : rootList.getSelectedValuesList()) roots.removeElement(s);
        if (!roots.isEmpty()) rootList.setSelectedIndex(0);
        rootList.requestFocusInWindow();
    }

    private boolean number(Map<String, Object> m, String key, JTextField f) {
        try {
            m.put(key, Long.parseLong(f.getText().trim()));
            return true;
        } catch (NumberFormatException e) {
            Ui.error(main, t("set.number", f.getAccessibleContext().getAccessibleName()));
            f.requestFocusInWindow();
            f.selectAll();
            return false;
        }
    }

    private void save() {
        Map<String, Object> m = new HashMap<>(config.map());
        List<String> r = new ArrayList<>();
        for (int i = 0; i < roots.size(); i++) r.add(roots.get(i));
        m.put("roots", r);
        m.put("exclusions", exclusions.getText().lines().map(String::trim).filter(s -> !s.isEmpty()).toList());
        m.put("schedule", MODES.get(schedule.getSelectedIndex()));
        m.put("language", LANGS.get(language.getSelectedIndex()));
        m.put("dailyTime", time.getText().trim());
        m.put("snapshotOnStart", onStart.isSelected());
        m.put("monitor", monitor.isSelected());
        if (!number(m, "intervalMinutes", minutes) || !number(m, "keepLast", keepLast) || !number(m, "keepDays", keepDays) || !number(m, "maxStoreMb", maxMb)) return;
        boolean lang = !config.str("language").equals(m.get("language"));
        Ui.quick(main, "config.set", m, x -> {
            show(Data.of(x));
            main.refresh();
            Ui.info(main, t("set.saved") + (lang ? "\n" + t("set.restartLang") : ""));
        });
    }
}
