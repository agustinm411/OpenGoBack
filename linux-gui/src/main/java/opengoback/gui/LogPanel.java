// SPDX-License-Identifier: GPL-2.0-only
package opengoback.gui;

import static opengoback.gui.I18n.t;

import java.awt.BorderLayout;
import java.awt.CardLayout;
import java.util.List;
import java.util.Map;
import javax.swing.JButton;
import javax.swing.JComboBox;
import javax.swing.JPanel;
import javax.swing.JTextField;

/** Registro de cambios en archivos y de la actividad del programa. */
final class LogPanel extends JPanel {
    private final MainFrame main;
    private final JComboBox<String> show = new JComboBox<>(new String[] {t("log.changes"), t("log.operations")});
    private final JTextField filter = new JTextField(24);
    private final CardLayout cards = new CardLayout();
    private final JPanel center = new JPanel(cards);
    private final Ui.Table changes = new Ui.Table(t("log.changes"))
        .col("col.date", 140, d -> I18n.date(d.str("utc"))).col("col.action", 100, d -> t("change." + d.str("kind")))
        .col("col.path", 520, d -> d.str("path") + (d.str("oldPath").isEmpty() ? "" : ", " + t("log.renamedFrom", d.str("oldPath")))).done();
    private final Ui.Table operations = new Ui.Table(t("log.operations"))
        .col("col.date", 140, d -> I18n.date(d.str("utc"))).col("col.action", 200, d -> t("op." + d.str("kind")))
        .col("col.result", 110, d -> t(d.bool("ok") ? "log.okYes" : "log.okNo")).col("col.detail", 380, d -> d.str("detail")).done();

    LogPanel(MainFrame main) {
        super(new BorderLayout());
        this.main = main;
        JButton apply = Ui.button("log.apply", this::load);
        filter.addActionListener(e -> load());
        show.addActionListener(e -> {
            boolean files = show.getSelectedIndex() == 0;
            filter.setEnabled(files);
            apply.setEnabled(files);
            load();
        });
        center.add(Ui.scroll(changes), "0");
        center.add(Ui.scroll(operations), "1");
        JPanel p = Ui.page();
        p.add(Ui.row(Ui.label("log.show", show), show, Ui.label("log.filter", filter), filter, apply), BorderLayout.NORTH);
        p.add(center, BorderLayout.CENTER);
        add(p);
    }

    void load() {
        boolean files = show.getSelectedIndex() == 0;
        cards.show(center, files ? "0" : "1");
        Ui.quick(main, files ? "changes.list" : "operations.list", files ? Map.of("filter", filter.getText().trim()) : Map.of(), r -> {
            List<Data> l = Data.list(r);
            (files ? changes : operations).setRows(l);
            main.say(t("files.items", l.size()));
        });
    }
}
