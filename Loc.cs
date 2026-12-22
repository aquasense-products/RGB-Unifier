using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace RgbZentrale;

/// <summary>
/// Sprache der App: Deutsch oder Englisch. Die deutschen Texte stehen im Code und sind zugleich der Schlüssel,
/// die englischen stehen in English.cs. Fehlt dort einer, erscheint der deutsche.
/// Die Sprache steht beim Start fest – beim Umstellen startet die App kurz neu.
/// Neue Texte: im Code Loc.T("…") bzw. Loc.F($"…{x}…") schreiben und in English.cs eintragen.
/// </summary>
public static partial class Loc
{
    /// <summary>true = Englisch.</summary>
    public static readonly bool English = IsEnglish();
    private static readonly Dictionary<string, string>? Table = English ? BuildEnglish() : null;

    private static bool IsEnglish()
    {
        string language = Settings.ReadLanguage();
        // noch nie gewählt: Sprache von Windows; alles außer Deutsch bekommt Englisch
        return language == "" ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "de" : language == "en";
    }

    /// <summary>Datum und Zahlen passend zur Sprache; ganz am Anfang aufrufen.</summary>
    public static void Init()
    {
        string want = English ? "en" : "de";
        if (CultureInfo.CurrentCulture.TwoLetterISOLanguageName == want) return;
        var culture = CultureInfo.GetCultureInfo(English ? "en-GB" : "de-DE");
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = culture;
    }

    /// <summary>Fester Text.</summary>
    public static string T(string german) => Table != null && Table.TryGetValue(german, out var text) ? text : german;

    /// <summary>Text mit eingesetzten Werten.</summary>
    public static string F(FormattableString german) => string.Format(CultureInfo.CurrentCulture, T(german.Format), german.GetArguments());

    /// <summary>Alle festen Texte aus einer XAML-Datei übersetzen (gleich nach InitializeComponent).</summary>
    public static void Apply(DependencyObject root)
    {
        if (Table == null) return;
        switch (root)
        {
            case TextBlock t when t.Inlines.Count <= 1: Set(t, TextBlock.TextProperty); break;
            case TextBox b: Set(b, FrameworkElement.TagProperty); break;   // Tag = grauer Hinweis im leeren Feld
            case ContentControl c: Set(c, ContentControl.ContentProperty); break;
        }
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) Apply(child);
    }

    private static void Set(DependencyObject o, DependencyProperty p)
    {
        if (o.GetValue(p) is string s && T(s) is var text && text != s) o.SetValue(p, text);
    }
}
