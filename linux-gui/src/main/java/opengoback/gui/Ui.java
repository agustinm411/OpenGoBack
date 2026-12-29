// SPDX-License-Identifier: GPL-2.0-only
package opengoback.gui;

import java.awt.BorderLayout;
import java.awt.Component;
import java.awt.Container;
import java.awt.Dimension;
import java.awt.FlowLayout;
import java.awt.KeyboardFocusManager;
import java.awt.Window;
import java.awt.event.ActionEvent;
import java.awt.event.KeyEvent;
import java.awt.event.MouseAdapter;
import java.awt.event.MouseEvent;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import java.util.concurrent.CompletionException;
import java.util.function.Consumer;
import javax.swing.AbstractAction;
import javax.swing.AbstractButton;
import javax.swing.BorderFactory;
import javax.swing.JButton;
import javax.swing.JCheckBox;
import javax.swing.JComponent;
import javax.swing.JDialog;
import javax.swing.JLabel;
import javax.swing.JMenu;
import javax.swing.JMenuItem;
import javax.swing.JOptionPane;
import javax.swing.JPanel;
import javax.swing.JProgressBar;
import javax.swing.JScrollPane;
import javax.swing.JTable;
import javax.swing.JTextArea;
import javax.swing.KeyStroke;
import javax.swing.ListSelectionModel;
import javax.swing.SwingConstants;
import javax.swing.SwingUtilities;
import javax.swing.table.AbstractTableModel;
import javax.swing.table.DefaultTableCellRenderer;

/** Piezas comunes: controles con nombre accesible, tablas, avisos y tareas largas. */
final class Ui {
    static Engine engine;

    private Ui() { }

    // ---- Texto con tecla de acceso ("&Archivo") ----

    static String plain(String s) { return s.replace("&", ""); }

    private static <T extends AbstractButton> T mnemonic(T b, String key) {
        String s = I18n.t(key);
        int i = s.indexOf('&');
        b.setText(plain(s));
        if (i >= 0) {
            b.setMnemonic(KeyEvent.getExtendedKeyCodeForChar(s.charAt(i + 1)));
            b.setDisplayedMnemonicIndex(i);
        }
        return b;
    }

    static JButton button(String key, Runnable action) {
        JButton b = mnemonic(new JButton(), key);
        b.addActionListener(e -> action.run());
        return b;
    }

    static JCheckBox check(String key, boolean on) { return mnemonic(new JCheckBox("", on), key); }
    static JMenu menu(String key) { return mnemonic(new JMenu(), key); }

    static JMenuItem item(String key, KeyStroke ks, Runnable action) {
        JMenuItem m = mnemonic(new JMenuItem(), key);
        if (ks != null) m.setAccelerator(ks);
        m.addActionListener(e -> action.run());
        return m;
    }

    static JLabel label(String key, JComponent target) {
        String s = I18n.t(key);
        JLabel l = new JLabel(plain(s));
        int i = s.indexOf('&');
        if (i >= 0) {
            l.setDisplayedMnemonic(KeyEvent.getExtendedKeyCodeForChar(s.charAt(i + 1)));
            l.setDisplayedMnemonicIndex(i);
        }
        l.setLabelFor(target);
        target.getAccessibleContext().setAccessibleName(plain(s));
        return l;
    }

    static JPanel row(Component... c) {
        JPanel p = new JPanel(new WrapLayout());
        for (Component x : c) p.add(x);
        return p;
    }

    static JPanel page() {
        JPanel p = new JPanel(new BorderLayout(8, 8));
        p.setBorder(BorderFactory.createEmptyBorder(12, 12, 12, 12));
        return p;
    }

    /** Fila de botones que salta de línea y pide el alto que necesita (texto grande, ventana angosta). */
    static final class WrapLayout extends FlowLayout {
        WrapLayout() { super(LEADING, 8, 6); }
        @Override public Dimension preferredLayoutSize(Container t) {
            int width = t.getWidth() > 0 ? t.getWidth() : Integer.MAX_VALUE;
            int x = 0, rowH = 0, h = 0, w = 0;
            for (Component c : t.getComponents()) {
                if (!c.isVisible()) continue;
                Dimension d = c.getPreferredSize();
                if (x > 0 && x + d.width + 2 * getHgap() > width) { h += rowH + getVgap(); x = 0; rowH = 0; }
                x += d.width + getHgap();
                rowH = Math.max(rowH, d.height);
                w = Math.max(w, x);
            }
            return new Dimension(w + getHgap(), h + rowH + 2 * getVgap());
        }
        @Override public Dimension minimumLayoutSize(Container t) { return new Dimension(100, preferredLayoutSize(t).height); }
    }

    static JTextArea readOnly(String text) {
        JTextArea a = new JTextArea(text);
        a.setEditable(false);
        a.setLineWrap(true);
        a.setWrapStyleWord(true);
        a.setOpaque(false);
        tabLeaves(a);
        return a;
    }

    /** Tab sale del control en vez de escribir una tabulación o recorrer celdas. */
    static void tabLeaves(JComponent c) {
        c.setFocusTraversalKeys(KeyboardFocusManager.FORWARD_TRAVERSAL_KEYS, null);
        c.setFocusTraversalKeys(KeyboardFocusManager.BACKWARD_TRAVERSAL_KEYS, null);
        if (c instanceof JTextArea || c instanceof JTable) {
            KeyboardFocusManager m = KeyboardFocusManager.getCurrentKeyboardFocusManager();
            c.setFocusTraversalKeys(KeyboardFocusManager.FORWARD_TRAVERSAL_KEYS, m.getDefaultFocusTraversalKeys(KeyboardFocusManager.FORWARD_TRAVERSAL_KEYS));
            c.setFocusTraversalKeys(KeyboardFocusManager.BACKWARD_TRAVERSAL_KEYS, m.getDefaultFocusTraversalKeys(KeyboardFocusManager.BACKWARD_TRAVERSAL_KEYS));
        }
    }

    // ---- Tablas ----

    interface Cell { Object get(Data d); }

    static final class Table extends JTable {
        private final List<String> names = new ArrayList<>();
        private final List<Cell> cells = new ArrayList<>();
        private List<Data> rows = List.of();
        private final AbstractTableModel model = new AbstractTableModel() {
            @Override public int getRowCount() { return rows.size(); }
            @Override public int getColumnCount() { return cells.size(); }
            @Override public String getColumnName(int c) { return names.get(c); }
            @Override public Object getValueAt(int r, int c) { return cells.get(c).get(rows.get(r)); }
        };

        Table(String accessibleName) {
            getAccessibleContext().setAccessibleName(accessibleName);
            setSelectionMode(ListSelectionModel.SINGLE_SELECTION);
            setFillsViewportHeight(true);
            setShowGrid(false);
            setAutoCreateRowSorter(false);
            getTableHeader().setReorderingAllowed(false);
            tabLeaves(this);
            freeTabKeys(this);
            setRowHeight(getFontMetrics(getFont()).getHeight() + 8);
            DefaultTableCellRenderer right = new DefaultTableCellRenderer();
            right.setHorizontalAlignment(SwingConstants.TRAILING);
            setDefaultRenderer(Number.class, right);
        }

        Table col(String key, int width, Cell c) {
            names.add(I18n.t(key));
            cells.add(c);
            widths.add(width);
            return this;
        }

        private final List<Integer> widths = new ArrayList<>();

        Table done() {
            setModel(model);
            for (int i = 0; i < widths.size(); i++) getColumnModel().getColumn(i).setPreferredWidth(widths.get(i));
            return this;
        }

        void onEnter(Runnable r) {
            getInputMap(WHEN_ANCESTOR_OF_FOCUSED_COMPONENT).put(KeyStroke.getKeyStroke(KeyEvent.VK_ENTER, 0), "abrir");
            getActionMap().put("abrir", new AbstractAction() {
                @Override public void actionPerformed(ActionEvent e) { if (getSelectedRow() >= 0) r.run(); }
            });
            addMouseListener(new MouseAdapter() {
                @Override public void mouseClicked(MouseEvent e) { if (e.getClickCount() == 2 && getSelectedRow() >= 0) r.run(); }
            });
        }

        void onKey(int key, Runnable r) {
            getInputMap(WHEN_ANCESTOR_OF_FOCUSED_COMPONENT).put(KeyStroke.getKeyStroke(key, 0), "tecla" + key);
            getActionMap().put("tecla" + key, new AbstractAction() {
                @Override public void actionPerformed(ActionEvent e) { r.run(); }
            });
        }

        void setRows(List<Data> l) {
            int keep = getSelectedRow();
            rows = l;
            model.fireTableDataChanged();
            if (!l.isEmpty()) {
                int r = Math.min(Math.max(keep, 0), l.size() - 1);
                changeSelection(r, keep < 0 ? 0 : Math.max(getSelectedColumn(), 0), false, false);
            }
        }

        List<Data> rows() { return rows; }
        Data selected() { int r = getSelectedRow(); return r < 0 || r >= rows.size() ? null : rows.get(r); }
        List<Data> selection() { List<Data> l = new ArrayList<>(); for (int r : getSelectedRows()) l.add(rows.get(r)); return l; }

        @Override public String getToolTipText(MouseEvent e) {
            int r = rowAtPoint(e.getPoint()), c = columnAtPoint(e.getPoint());
            return r < 0 || c < 0 ? null : String.valueOf(getValueAt(r, c));
        }
    }

    static JScrollPane scroll(JComponent c) {
        JScrollPane p = new JScrollPane(c);
        freeTabKeys(p);
        return p;
    }

    /** Deja libres Ctrl+RePág y Ctrl+AvPág para cambiar de pestaña. */
    private static void freeTabKeys(JComponent c) {
        for (int k : new int[] {KeyEvent.VK_PAGE_UP, KeyEvent.VK_PAGE_DOWN})
            c.getInputMap(JComponent.WHEN_ANCESTOR_OF_FOCUSED_COMPONENT).put(KeyStroke.getKeyStroke(k, java.awt.event.InputEvent.CTRL_DOWN_MASK), "none");
    }

    // ---- Avisos ----

    static void info(Component parent, String text) { message(parent, text, JOptionPane.INFORMATION_MESSAGE); }
    static void error(Component parent, String text) { message(parent, text, JOptionPane.ERROR_MESSAGE); }

    private static void message(Component parent, String text, int type) {
        Object body = text;
        if (text.lines().count() > 12 || text.length() > 1200) {
            JTextArea a = readOnly(text);
            a.setRows(14);
            a.setColumns(60);
            a.setCaretPosition(0);
            a.getAccessibleContext().setAccessibleName(text.lines().findFirst().orElse(""));
            body = scroll(a);
        } else {
            body = "<html><body style='width:360px'>" + text.replace("&", "&amp;").replace("<", "&lt;").replace("\n", "<br>") + "</body></html>";
            JLabel l = new JLabel((String) body);
            l.getAccessibleContext().setAccessibleName(text);
            body = l;
        }
        Object[] options = {I18n.t("ok")};
        JOptionPane p = new JOptionPane(body, type, JOptionPane.DEFAULT_OPTION, null, options, options[0]);
        p.getAccessibleContext().setAccessibleDescription(text);
        JDialog d = p.createDialog(parent, type == JOptionPane.ERROR_MESSAGE ? I18n.t("error") : "OpenGoBack");
        d.getAccessibleContext().setAccessibleDescription(text);
        d.setVisible(true);
        d.dispose();
    }

    static boolean ask(Component parent, String text, String yesKey) {
        Object[] o = {plain(I18n.t(yesKey)), I18n.t("cancel")};
        return JOptionPane.showOptionDialog(parent, text, "OpenGoBack", JOptionPane.DEFAULT_OPTION, JOptionPane.WARNING_MESSAGE, null, o, o[1]) == 0;
    }

    static void escCloses(JDialog d) {
        d.getRootPane().registerKeyboardAction(e -> d.dispose(), KeyStroke.getKeyStroke(KeyEvent.VK_ESCAPE, 0), JComponent.WHEN_IN_FOCUSED_WINDOW);
    }

    // ---- Llamadas al núcleo ----

    private static String reason(Throwable t) {
        while (t instanceof CompletionException && t.getCause() != null) t = t.getCause();
        return t.getMessage() == null ? t.toString() : t.getMessage();
    }

    /** Consulta corta, sin ventana de progreso. */
    static void quick(Component parent, String method, Map<String, ?> params, Consumer<Object> ok) {
        engine.call(method, params, null).result().whenComplete((r, t) -> SwingUtilities.invokeLater(() -> {
            if (t != null) error(parent, reason(t));
            else ok.accept(r);
        }));
    }

    /** Operación larga: muestra el avance y permite cancelar. */
    static void run(Component parent, String title, String method, Map<String, ?> params, Consumer<Object> ok) {
        Window owner = parent instanceof Window w ? w : SwingUtilities.getWindowAncestor(parent);
        JDialog d = new JDialog(owner, plain(title), JDialog.ModalityType.DOCUMENT_MODAL);
        JLabel text = new JLabel(I18n.t("working"));
        JProgressBar bar = new JProgressBar();
        bar.setIndeterminate(true);
        bar.getAccessibleContext().setAccessibleName(plain(title));
        JPanel p = page();
        p.add(text, BorderLayout.NORTH);
        p.add(bar, BorderLayout.CENTER);
        Engine.Request[] req = new Engine.Request[1];
        JButton cancel = new JButton(I18n.t("cancel"));
        cancel.addActionListener(e -> {
            cancel.setEnabled(false);
            text.setText(I18n.t("cancelling"));
            engine.cancel(req[0].id());
        });
        p.add(row(cancel), BorderLayout.SOUTH);
        d.add(p);
        d.setDefaultCloseOperation(JDialog.DO_NOTHING_ON_CLOSE);
        d.getRootPane().registerKeyboardAction(e -> cancel.doClick(), KeyStroke.getKeyStroke(KeyEvent.VK_ESCAPE, 0), JComponent.WHEN_IN_FOCUSED_WINDOW);
        d.pack();
        d.setSize(Math.max(d.getWidth(), 560), d.getHeight());
        d.setLocationRelativeTo(owner);

        req[0] = engine.call(method, params, pr -> SwingUtilities.invokeLater(() -> {
            if (!cancel.isEnabled()) return;
            long done = pr.num("done"), total = pr.num("total");
            text.setText(I18n.t("phase." + pr.str("phase")) + (done > 0 ? " (" + done + (total > 0 ? " / " + total : "") + ")" : ""));
            bar.setIndeterminate(total <= 0);
            if (total > 0) bar.setValue((int) (done * 100 / total));
        }));
        Object[] value = new Object[1];
        Throwable[] fail = new Throwable[1];
        boolean[] finished = new boolean[1];
        req[0].result().whenComplete((r, t) -> SwingUtilities.invokeLater(() -> {
            value[0] = r;
            fail[0] = t;
            finished[0] = true;
            d.dispose();
        }));
        // Las operaciones muy cortas terminan sin que la ventana aparezca y distraiga.
        SwingUtilities.invokeLater(() -> {
            if (!finished[0]) d.setVisible(true);
            if (fail[0] != null) error(parent, reason(fail[0]));
            else if (finished[0]) ok.accept(value[0]);
        });
    }
}
