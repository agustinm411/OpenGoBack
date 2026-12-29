// SPDX-License-Identifier: GPL-2.0-only
package opengoback.gui;

import static opengoback.gui.I18n.t;

import java.awt.BorderLayout;
import java.awt.Dimension;
import java.awt.GridBagConstraints;
import java.awt.GridBagLayout;
import java.awt.Insets;
import java.awt.event.KeyEvent;
import java.util.List;
import java.util.Map;
import javax.swing.DefaultComboBoxModel;
import javax.swing.JButton;
import javax.swing.JComboBox;
import javax.swing.JComponent;
import javax.swing.JDialog;
import javax.swing.JFileChooser;
import javax.swing.JPanel;
import javax.swing.JTextField;
import javax.swing.ListSelectionModel;

/** Recuperación selectiva: explorar, buscar y restaurar archivos de un punto. */
final class FilesPanel extends JPanel {
    private record Point(long id, String text) { @Override public String toString() { return text; } }

    private final MainFrame main;
    private final JComboBox<Point> point = new JComboBox<>();
    private final JTextField folder = new JTextField(), search = new JTextField(20);
    private final Ui.Table table = new Ui.Table(t("tab.files"));
    private final JButton up = Ui.button("files.up", this::up);
    private String path = "";
    private boolean filling;

    FilesPanel(MainFrame main) {
        super(new BorderLayout());
        this.main = main;
        table.col("col.name", 260, d -> d.str("name")).col("col.kind", 70, d -> t("type." + d.str("type")))
            .col("col.size", 80, d -> d.str("type").equals("f") ? I18n.size(d.num("size")) : "")
            .col("col.modified", 130, d -> I18n.date(d.str("modifiedUtc"))).col("col.path", 320, d -> d.str("path")).done();
        table.setSelectionMode(ListSelectionModel.MULTIPLE_INTERVAL_SELECTION);
        table.onEnter(this::open);
        table.onKey(KeyEvent.VK_BACK_SPACE, this::up);
        folder.setEditable(false);
        search.addActionListener(e -> find());
        point.addActionListener(e -> { if (!filling) load(path); });

        JPanel top = new JPanel(new GridBagLayout());
        line(top, 0, Ui.label("files.point", point), point, null);
        line(top, 1, Ui.label("files.folder", folder), folder, up);
        line(top, 2, Ui.label("files.search", search), search, Ui.button("files.searchButton", this::find));

        JPanel p = Ui.page();
        p.add(top, BorderLayout.NORTH);
        p.add(Ui.scroll(table), BorderLayout.CENTER);
        p.add(Ui.row(Ui.button("files.open", this::open), Ui.button("files.restore", () -> restore(null)),
            Ui.button("files.restoreTo", this::restoreTo), Ui.button("files.history", this::history)), BorderLayout.SOUTH);
        add(p);
    }

    private static void line(JPanel p, int y, JComponent label, JComponent field, JComponent extra) {
        GridBagConstraints c = new GridBagConstraints();
        c.gridy = y;
        c.insets = new Insets(3, 0, 3, 8);
        c.anchor = GridBagConstraints.LINE_START;
        p.add(label, c);
        c.fill = GridBagConstraints.HORIZONTAL;
        c.weightx = 1;
        if (extra == null) c.gridwidth = 2;
        p.add(field, c);
        c.weightx = 0;
        c.gridwidth = 1;
        if (extra != null) p.add(extra, c);
    }

    void setPoints(List<Data> points) {
        long keep = selectedPoint();
        filling = true;
        DefaultComboBoxModel<Point> m = new DefaultComboBoxModel<>();
        for (Data d : points) m.addElement(new Point(d.num("id"), d.num("id") + ". " + I18n.date(d.str("createdUtc")) + ". " + d.str("label")));
        point.setModel(m);
        select(keep);
        filling = false;
        if (points.isEmpty()) table.setRows(List.of());
        else load(path);
    }

    private boolean select(long id) {
        for (int i = 0; i < point.getItemCount(); i++) if (point.getItemAt(i).id == id) { point.setSelectedIndex(i); return true; }
        return false;
    }

    private long selectedPoint() { return point.getSelectedItem() instanceof Point p ? p.id : 0; }

    void browse(long id) {
        filling = true;
        select(id);
        filling = false;
        load("");
        table.requestFocusInWindow();
    }

    private void load(String folderPath) {
        long id = selectedPoint();
        if (id == 0) return;
        Ui.quick(main, "files.list", Map.of("snapshot", id, "path", folderPath), r -> {
            List<Data> l = Data.list(r);
            path = folderPath;
            folder.setText(path.isEmpty() ? t("files.roots") : path);
            up.setEnabled(!path.isEmpty());
            table.clearSelection();
            table.setRows(l);
            main.say(folder.getText() + ". " + t("files.items", l.size()));
        });
    }

    private void open() {
        Data d = table.selected();
        if (d == null) { Ui.info(main, t("files.select")); return; }
        if (d.str("type").equals("d")) load(d.str("path"));
        else history();
    }

    private void up() {
        if (path.isEmpty()) return;
        boolean isRoot = main.pointRoots(selectedPoint()).contains(path);
        int i = path.lastIndexOf('/');
        load(isRoot || i < 0 ? "" : i == 0 ? "/" : path.substring(0, i));
        table.requestFocusInWindow();
    }

    private void find() {
        if (search.getText().isBlank() || selectedPoint() == 0) { load(path); return; }
        Ui.quick(main, "files.search", Map.of("snapshot", selectedPoint(), "text", search.getText().trim()), r -> {
            List<Data> l = Data.list(r);
            table.clearSelection();
            table.setRows(l);
            String s = t("files.found", l.size());
            main.say(s);
            if (l.isEmpty()) Ui.info(main, s);
            else table.requestFocusInWindow();
        });
    }

    private void restore(String target) {
        List<String> paths = table.selection().stream().map(d -> d.str("path")).toList();
        if (paths.isEmpty()) { Ui.info(main, t("files.select")); return; }
        RestoreDialog.open(main, selectedPoint(), t("restore.filesTitle", selectedPoint()), paths, target);
    }

    private String chooseTarget() {
        JFileChooser c = new JFileChooser();
        c.setFileSelectionMode(JFileChooser.DIRECTORIES_ONLY);
        c.setDialogTitle(t("files.target"));
        return c.showDialog(main, t("ok")) == JFileChooser.APPROVE_OPTION ? c.getSelectedFile().getAbsolutePath() : null;
    }

    private void restoreTo() {
        if (table.selected() == null) { Ui.info(main, t("files.select")); return; }
        String to = chooseTarget();
        if (to != null) restore(to);
    }

    private void history() {
        Data f = table.selected();
        if (f == null || !f.str("type").equals("f")) { Ui.info(main, t("files.selectFile")); return; }
        Ui.quick(main, "files.history", Map.of("path", f.str("path")), r -> {
            JDialog d = new JDialog(main, t("files.historyTitle", f.str("name")), JDialog.ModalityType.DOCUMENT_MODAL);
            Ui.Table tb = new Ui.Table(d.getTitle()).col("col.modified", 150, x -> I18n.date(x.str("modifiedUtc"))).col("col.size", 90, x -> I18n.size(x.num("size")))
                .col("tab.points", 200, x -> x.num("snapshot") + ". " + I18n.date(x.str("snapshotUtc"))).done();
            tb.setRows(Data.list(r));
            JPanel p = Ui.page();
            p.add(Ui.scroll(tb), BorderLayout.CENTER);
            p.add(Ui.row(
                Ui.button("files.historyRestore", () -> version(d, tb, f, null)),
                Ui.button("files.restoreTo", () -> { String to = chooseTarget(); if (to != null) version(d, tb, f, to); }),
                Ui.button("close", d::dispose)), BorderLayout.SOUTH);
            d.add(p);
            Ui.escCloses(d);
            d.setMinimumSize(new Dimension(480, 300));
            d.setSize(620, 380);
            d.setLocationRelativeTo(main);
            d.setVisible(true);
        });
    }

    private void version(JDialog d, Ui.Table tb, Data file, String target) {
        Data v = tb.selected();
        if (v == null) return;
        d.dispose();
        RestoreDialog.open(main, v.num("snapshot"), t("restore.filesTitle", v.num("snapshot")), List.of(file.str("path")), target);
    }
}
