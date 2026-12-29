// SPDX-License-Identifier: GPL-2.0-only
package opengoback.gui;

import static opengoback.gui.I18n.t;

import java.awt.BorderLayout;
import java.awt.Dimension;
import java.awt.GridLayout;
import java.awt.event.KeyEvent;
import java.util.List;
import java.util.Map;
import javax.swing.JButton;
import javax.swing.JCheckBox;
import javax.swing.JDialog;
import javax.swing.JOptionPane;
import javax.swing.JPanel;
import javax.swing.JTextArea;
import javax.swing.JTextField;

/** Pestaña principal: lista de puntos y acciones sobre ellos. */
final class PointsPanel extends JPanel {
    private final MainFrame main;
    private final JTextArea summary = Ui.readOnly("");
    final Ui.Table table = new Ui.Table(t("tab.points"));
    private final JButton[] onSelection;

    PointsPanel(MainFrame main) {
        super(new BorderLayout());
        this.main = main;
        table.col("col.date", 140, d -> I18n.date(d.str("createdUtc"))).col("col.label", 260, d -> d.str("label"))
            .col("col.kind", 90, d -> t("kind." + d.str("kind"))).col("col.changes", 70, d -> d.num("changes"))
            .col("col.files", 80, d -> d.num("files")).col("col.size", 80, d -> I18n.size(d.num("totalBytes")))
            .col("col.pinned", 80, d -> t(d.bool("pinned") ? "yes" : "no")).col("col.id", 70, d -> d.num("id")).done();
        JButton restore = Ui.button("points.restore", this::restore), browse = Ui.button("points.browse", this::browse);
        onSelection = new JButton[] {restore, browse, Ui.button("points.compare", this::compare), Ui.button("points.edit", this::edit), Ui.button("points.delete", this::delete)};
        JPanel buttons = Ui.row(Ui.button("points.create", this::create));
        for (JButton b : onSelection) buttons.add(b);
        table.onEnter(this::browse);
        table.onKey(KeyEvent.VK_DELETE, this::delete);
        summary.getAccessibleContext().setAccessibleName(t("tab.points"));

        JPanel p = Ui.page();
        p.add(summary, BorderLayout.NORTH);
        p.add(Ui.scroll(table), BorderLayout.CENTER);
        p.add(buttons, BorderLayout.SOUTH);
        add(p);
    }

    void show(Data status, List<Data> points) {
        String s = points.isEmpty() ? t("status.empty")
            : t("status.summary", points.size(), I18n.date(status.str("lastSnapshotUtc")), I18n.size(status.num("storeBytes")), I18n.size(status.num("freeBytes")));
        s += "\n" + t(!status.bool("daemonRunning") ? "status.daemonOff" : status.bool("configured") ? "status.daemonOn" : "status.daemonWaiting");
        if (status.num("pendingBootRestore") > 0) s += "\n" + t("status.pending", status.num("pendingBootRestore"));
        summary.setText(s);
        summary.setCaretPosition(0);
        table.setRows(points);
        for (JButton b : onSelection) b.setEnabled(!points.isEmpty());
    }

    void create() {
        String label = JOptionPane.showInputDialog(main, t("points.createPrompt"), Ui.plain(t("points.create")), JOptionPane.PLAIN_MESSAGE);
        if (label == null) return;
        Ui.run(main, t("points.create"), "snapshots.create", Map.of("label", label), r -> {
            Data s = Data.of(r);
            table.clearSelection();
            main.refresh();
            String text = t("points.created", s.num("id"), s.num("files"), s.num("changes"));
            if (s.num("skipped") == 0) { Ui.info(main, text); return; }
            Ui.quick(main, "snapshots.skipped", Map.of("id", s.num("id")), k -> {
                StringBuilder b = new StringBuilder(text).append("\n\n").append(t("points.skipped", s.num("skipped")));
                for (Data d : Data.list(k)) b.append('\n').append(d.str("path")).append(": ").append(d.str("reason"));
                Ui.info(main, b.toString());
            });
        });
    }

    private void restore() {
        Data d = table.selected();
        if (d != null) RestoreDialog.open(main, d.num("id"), t("restore.title", d.num("id"), I18n.date(d.str("createdUtc"))), List.of(), null);
    }

    private void browse() { Data d = table.selected(); if (d != null) main.browse(d.num("id")); }

    private void compare() {
        int i = table.getSelectedRow();
        if (i < 0) return;
        if (i + 1 >= table.rows().size()) { Ui.info(main, t("points.first")); return; }
        long to = table.rows().get(i).num("id"), from = table.rows().get(i + 1).num("id");
        Ui.run(main, t("points.compare"), "snapshots.diff", Map.of("from", from, "to", to), r -> {
            List<Data> l = Data.list(r);
            if (l.isEmpty()) { Ui.info(main, t("points.noDiff")); return; }
            JDialog d = new JDialog(main, t("points.diffTitle", from, to), JDialog.ModalityType.DOCUMENT_MODAL);
            Ui.Table tb = new Ui.Table(d.getTitle()).col("col.action", 110, x -> t("change." + x.str("kind"))).col("col.path", 560, x -> x.str("path"))
                .col("col.size", 90, x -> I18n.size(x.num("newSize"))).done();
            tb.setRows(l);
            JPanel p = Ui.page();
            p.add(Ui.scroll(tb), BorderLayout.CENTER);
            p.add(Ui.row(Ui.button("close", d::dispose)), BorderLayout.SOUTH);
            d.add(p);
            Ui.escCloses(d);
            d.setMinimumSize(new Dimension(480, 320));
            d.setSize(780, 500);
            d.setLocationRelativeTo(main);
            d.setVisible(true);
        });
    }

    private void edit() {
        Data d = table.selected();
        if (d == null) return;
        JTextField label = new JTextField(d.str("label"), 30);
        JCheckBox pin = Ui.check("points.pin", d.bool("pinned"));
        JPanel p = new JPanel(new GridLayout(0, 1, 4, 6));
        p.add(Ui.label("points.createPrompt", label));
        p.add(label);
        p.add(pin);
        Object[] o = {t("ok"), t("cancel")};
        if (JOptionPane.showOptionDialog(main, p, Ui.plain(t("points.edit")), JOptionPane.DEFAULT_OPTION, JOptionPane.PLAIN_MESSAGE, null, o, o[0]) != 0) return;
        Ui.quick(main, "snapshots.update", Map.of("id", d.num("id"), "label", label.getText(), "pinned", pin.isSelected()), r -> main.refresh());
    }

    private void delete() {
        Data d = table.selected();
        if (d == null || !Ui.ask(main, t("points.deleteAsk", d.num("id"), I18n.date(d.str("createdUtc"))), "points.delete")) return;
        Ui.run(main, t("points.delete"), "snapshots.delete", Map.of("id", d.num("id")), r -> {
            main.refresh();
            main.say(t("points.deleted", Data.of(r).num("snapshots"), I18n.size(Data.of(r).num("freedBytes"))));
        });
    }
}
