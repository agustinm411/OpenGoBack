// SPDX-License-Identifier: GPL-2.0-only
package opengoback.gui;

import static opengoback.gui.I18n.t;

import java.awt.BorderLayout;
import java.awt.Component;
import java.awt.Dimension;
import java.awt.GridLayout;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import javax.swing.JButton;
import javax.swing.JCheckBox;
import javax.swing.JDialog;
import javax.swing.JLabel;
import javax.swing.JPanel;
import javax.swing.JTextArea;
import javax.swing.SwingUtilities;

/** Muestra qué cambiará antes de restaurar y pide la confirmación. */
final class RestoreDialog extends JDialog {
    private static final int SHOWN = 1000;
    private final MainFrame main;
    private final long point;
    private final List<String> paths;
    private final String target;
    private final JTextArea summary = Ui.readOnly("");
    private final Ui.Table table = new Ui.Table(t("restore.plan"))
        .col("col.action", 150, d -> t("action." + d.str("action"))).col("col.kind", 70, d -> t("type." + d.str("type"))).col("col.path", 520, d -> d.str("path")).done();
    private final JLabel more = new JLabel(" ");
    private final JCheckBox mirror, safety;
    private final JButton now;

    /** Calcula primero el plan; solo abre la ventana si hay algo que hacer. */
    static void open(MainFrame main, long point, String title, List<String> paths, String target) {
        boolean whole = paths.isEmpty();
        Ui.run(main, title, "restore.plan", options(point, paths, target, whole, true), r -> {
            RestoreDialog d = new RestoreDialog(main, point, title, paths, target, whole);
            d.show(Data.of(r));
            d.setVisible(true);
        });
    }

    private static Map<String, Object> options(long point, List<String> paths, String target, boolean mirror, boolean safety) {
        Map<String, Object> m = new HashMap<>();
        m.put("snapshot", point);
        m.put("paths", paths);
        m.put("target", target);
        m.put("mirror", mirror);
        m.put("safety", safety);
        return m;
    }

    private RestoreDialog(MainFrame main, long point, String title, List<String> paths, String target, boolean whole) {
        super(main, title, ModalityType.DOCUMENT_MODAL);
        this.main = main;
        this.point = point;
        this.paths = paths;
        this.target = target;
        mirror = Ui.check("restore.mirror", whole);
        safety = Ui.check("restore.safety", true);
        mirror.addActionListener(e -> Ui.run(this, title, "restore.plan", options(point, paths, target, mirror.isSelected(), true), r -> show(Data.of(r))));
        now = Ui.button("restore.now", this::restore);

        JPanel top = new JPanel(new BorderLayout(8, 8));
        summary.getAccessibleContext().setAccessibleName(title);
        top.add(summary, BorderLayout.CENTER);
        JPanel options = new JPanel(new GridLayout(0, 1, 4, 4));
        if (target == null) { options.add(mirror); options.add(safety); }
        options.add(more);
        JPanel bottom = new JPanel(new BorderLayout());
        bottom.add(options, BorderLayout.CENTER);
        JPanel buttons = Ui.row(now);
        if (whole && target == null && main.status.bool("bootRecovery") && main.status.bool("elevated")) buttons.add(Ui.button("restore.boot", this::onBoot));
        JButton cancel = new JButton(t("cancel"));
        cancel.addActionListener(e -> dispose());
        buttons.add(cancel);
        bottom.add(buttons, BorderLayout.SOUTH);

        JPanel p = Ui.page();
        p.add(top, BorderLayout.NORTH);
        p.add(Ui.scroll(table), BorderLayout.CENTER);
        p.add(bottom, BorderLayout.SOUTH);
        add(p);
        Ui.escCloses(this);
        setMinimumSize(new Dimension(560, 420));
        setSize(820, 560);
        setLocationRelativeTo(main);
    }

    private void show(Data plan) {
        List<Data> items = plan.items("items");
        table.setRows(items.subList(0, Math.min(SHOWN, items.size())));
        String s = items.isEmpty() ? t("restore.nothing")
            : t("restore.summary", plan.num("create"), plan.num("replace"), plan.num("meta"), plan.num("delete"), I18n.size(plan.num("bytes")));
        if (target == null && items.stream().anyMatch(i -> isSystem(i.str("path")))) s += "\n" + t("restore.systemWarn");
        summary.setText(s);
        summary.setCaretPosition(0);
        more.setText(items.size() > SHOWN ? t("restore.planMore", SHOWN, items.size()) : " ");
        now.setEnabled(!items.isEmpty());
        SwingUtilities.invokeLater(summary::requestFocusInWindow);
    }

    private static boolean isSystem(String p) {
        for (String d : new String[] {"/boot/", "/usr/", "/lib", "/bin/", "/sbin/", "/var/lib/", "/etc/"}) if (p.startsWith(d)) return true;
        return false;
    }

    private void restore() {
        Ui.run(this, getTitle(), "restore.run", options(point, paths, target, mirror.isSelected(), safety.isSelected()), r -> {
            dispose();
            main.refresh();
            showResult(main, Data.of(r));
        });
    }

    private static void showResult(Component parent, Data r) {
        StringBuilder b = new StringBuilder(t("restore.done", r.num("restored"), r.num("deleted")));
        if (r.num("safetySnapshot") > 0) b.append('\n').append(t("restore.safetyDone", r.num("safetySnapshot")));
        List<String> errors = r.strings("errors");
        if (errors.isEmpty()) { Ui.info(parent, b.toString()); return; }
        b.append("\n\n").append(t("restore.errors", errors.size())).append('\n').append(String.join("\n", errors));
        Ui.error(parent, b.toString());
    }

    private void onBoot() {
        Ui.quick(this, "boot.schedule", Map.of("snapshot", point, "mirror", mirror.isSelected()), r -> {
            dispose();
            main.refresh();
            Ui.info(main, t("restore.bootDone", point));
        });
    }
}
