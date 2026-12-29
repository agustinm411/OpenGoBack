// SPDX-License-Identifier: GPL-2.0-only
using System.Windows.Markup;
using OpenGoBack.Core;

namespace OpenGoBack.Windows;

/// <summary>Texto traducido en XAML: {l:Tr clave}. Con Plain=True quita la tecla de acceso.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class Tr(string key) : MarkupExtension
{
    [ConstructorArgument("key")] public string Key { get; set; } = key;
    public bool Plain { get; set; }

    public override object ProvideValue(IServiceProvider sp) => Plain ? PlainText(Key) : Access(Key);
    public static string Access(string key) => I18n.T(key).Replace("_", "__").Replace('&', '_');
    public static string PlainText(string key) => I18n.T(key).Replace("&", "");
}

/// <summary>Fila de una lista: celdas visibles, frase para lectores de pantalla y dato original.</summary>
public sealed class Row(object data, params (string Column, string Text)[] cells)
{
    public object Data { get; } = data;
    public string[] Cells { get; } = cells.Select(c => c.Text).ToArray();
    public string Spoken { get; } = string.Join(", ", cells.Where(c => c.Text.Length > 0).Select((c, i) => i == 0 ? c.Text : I18n.T(c.Column) + ": " + c.Text));
    public override string ToString() => Spoken;
}
