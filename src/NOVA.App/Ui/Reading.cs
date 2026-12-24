using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Nova.App.Ui;

/// <summary>Textos con formato: Markdown y código con colores.</summary>
static partial class Reading
{
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas");

    public static RichTextBox Page(FlowDocument doc)
    {
        var r = new RichTextBox(doc) { IsReadOnly = true, IsDocumentEnabled = true, Background = Brushes.Transparent, BorderThickness = new(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new(6) };
        return r.Res(Control.ForegroundProperty, "Text");
    }

    // ---------- Código ----------

    [GeneratedRegex("""(?<c>//[^\n]*|/\*[\s\S]*?\*/|<!--[\s\S]*?-->|(?<=^|\s)#(?![0-9a-fA-F]{3,8}\b)[^\n]*|(?<=^|\s)--[^\n]*)|(?<s>"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])*'|`(?:\\.|[^`\\])*`)|(?<n>\b\d[\d_.xXa-fA-F]*\b)|(?<k>\b(?:abstract|and|as|async|await|base|bool|break|case|catch|class|const|continue|def|default|delete|do|elif|else|enum|export|extends|false|False|finally|float|for|foreach|from|function|if|implements|import|in|int|interface|internal|is|lambda|let|long|namespace|new|None|not|null|or|out|override|package|pass|private|protected|public|raise|readonly|record|ref|return|sealed|self|static|string|struct|super|switch|this|throw|true|True|try|type|typeof|using|var|virtual|void|while|with|yield|SELECT|FROM|WHERE|INSERT|UPDATE|DELETE|CREATE|TABLE|JOIN|ON|AND|OR|ORDER|GROUP|BY|INTO|VALUES|select|where|insert|update|create|table|join|order|group|by|into|values)\b)|(?<t></?[A-Za-z][\w:.-]*|/?>)""", RegexOptions.Multiline)]
    private static partial Regex Tokens();

    public static FlowDocument Code(string text)
    {
        bool dark = Theme.Current.Dark;
        Brush B(string d, string l) { var b = new SolidColorBrush(Theme.Parse(dark ? d : l)); b.Freeze(); return b; }
        Brush comment = B("#6F8B74", "#5F7A64"), str = B("#E0A87E", "#A3541B"), num = B("#B5CEA8", "#1C7A4B"), key = B("#8FA8FF", "#3A4FD0"), tag = B("#6CC7D9", "#147A90");
        var p = new Paragraph { Margin = new(0) };
        int at = 0;
        foreach (Match m in Tokens().Matches(text))
        {
            if (m.Index > at) p.Inlines.Add(new Run(text[at..m.Index]));
            p.Inlines.Add(new Run(m.Value) { Foreground = m.Groups["c"].Success ? comment : m.Groups["s"].Success ? str : m.Groups["n"].Success ? num : m.Groups["k"].Success ? key : tag });
            at = m.Index + m.Length;
        }
        p.Inlines.Add(new Run(text[at..]));
        return new FlowDocument(p) { FontFamily = Mono, FontSize = 12.5, PageWidth = 2400 }; // ancho fijo: el código no se parte
    }

    // ---------- Markdown ----------

    [GeneratedRegex(@"\*\*(?<b>.+?)\*\*|~~(?<s>.+?)~~|`(?<c>[^`]+)`|!?\[(?<l>[^\]]*)\]\((?<u>[^)\s]+)[^)]*\)|(?<u2>https?://[^\s<>)]+)|(?<![\w*])[*](?<i>[^*\s][^*]*)[*]|(?<!\w)_(?<i>[^_\s][^_]*)_(?!\w)")]
    private static partial Regex Inlines();
    [GeneratedRegex(@"^(?<in>\s*)(?:(?<dot>[-*+])|(?<n>\d+)[.)])\s+(?:\[(?<x>[ xX])\]\s+)?(?<t>.*)$")]
    private static partial Regex ListItem();
    [GeneratedRegex(@"^\s*\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)*\|?\s*$")]
    private static partial Regex TableRule();

    static void Fill(InlineCollection to, string s)
    {
        int at = 0;
        foreach (Match m in Inlines().Matches(s))
        {
            if (m.Index > at) to.Add(new Run(s[at..m.Index]));
            string V(string g) => m.Groups[g].Value;
            if (m.Groups["b"].Success) { var b = new Bold(); Fill(b.Inlines, V("b")); to.Add(b); }
            else if (m.Groups["s"].Success) to.Add(new Run(V("s")) { TextDecorations = TextDecorations.Strikethrough });
            else if (m.Groups["c"].Success) { var c = new Run(V("c")) { FontFamily = Mono }; c.SetResourceReference(TextElement.BackgroundProperty, "Raised"); to.Add(c); }
            else if (m.Groups["i"].Success) { var i = new Italic(); Fill(i.Inlines, V("i")); to.Add(i); }
            else
            {
                var url = V("u") + V("u2"); var text = m.Groups["u2"].Success ? url : V("l");
                // Solo direcciones web: un documento no debe poder abrir programas.
                if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https") { var h = new Hyperlink(new Run(text)) { ToolTip = url, Cursor = System.Windows.Input.Cursors.Hand }; h.SetResourceReference(TextElement.ForegroundProperty, "Accent"); h.Click += (_, _) => Files.Launch.Open(u.AbsoluteUri); to.Add(h); }
                else to.Add(new Underline(new Run(text)));
            }
            at = m.Index + m.Length;
        }
        if (at < s.Length) to.Add(new Run(s[at..]));
    }

    public static FlowDocument Markdown(string text)
    {
        var doc = new FlowDocument { FontFamily = (FontFamily)Application.Current.Resources["UiFont"], FontSize = 13.5, PagePadding = new(4) };
        var lines = text.ReplaceLineEndings("\n").Split('\n'); Paragraph? open = null;
        Paragraph Add(string s, Thickness margin) { var p = new Paragraph { Margin = margin }; Fill(p.Inlines, s); doc.Blocks.Add(p); return p; }
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd(); var t = line.TrimStart();
            if (t.StartsWith("```"))
            {
                int end = i + 1; while (end < lines.Length && !lines[end].TrimStart().StartsWith("```")) end++;
                var code = new Paragraph(new Run(string.Join("\n", lines[(i + 1)..end]))) { FontFamily = Mono, FontSize = 12.5, Margin = new(0, 8, 0, 8), Padding = new(12, 9, 12, 9) }; code.SetResourceReference(TextElement.BackgroundProperty, "Raised"); doc.Blocks.Add(code); i = end; open = null; continue;
            }
            if (t.Length == 0) { open = null; continue; }
            if (t.TrimStart('#') is var h && h.Length < t.Length && t.Length - h.Length <= 6 && h.StartsWith(' ')) { int level = t.Length - h.Length; var p = Add(h.Trim().TrimEnd('#').TrimEnd(), new(0, i == 0 ? 0 : 14, 0, 5)); p.FontSize = Math.Max(14, 27 - level * 3.2); p.FontWeight = FontWeights.SemiBold; open = null; continue; }
            if (t.Length >= 3 && t.Distinct().Count() == 1 && t[0] is '-' or '*' or '_' && t.Length >= 3 && t.All(c => c == t[0])) { var r = new Paragraph { BorderThickness = new(0, 0, 0, 1), Margin = new(0, 2, 0, 12), FontSize = 4 }; r.SetResourceReference(Block.BorderBrushProperty, "Line"); doc.Blocks.Add(r); open = null; continue; }
            if (t.Contains('|') && i + 1 < lines.Length && TableRule().IsMatch(lines[i + 1]))
            {
                int end = i + 2; while (end < lines.Length && lines[end].Contains('|')) end++;
                doc.Blocks.Add(Grid([.. lines[i..(i + 1)], .. lines[(i + 2)..end]])); i = end - 1; open = null; continue;
            }
            if (t[0] == '>') { var q = Add(t.TrimStart('>', ' '), new(0, 0, 0, 0)); q.BorderThickness = new(3, 0, 0, 0); q.Padding = new(12, 2, 0, 2); q.SetResourceReference(Block.BorderBrushProperty, "Accent"); q.SetResourceReference(TextElement.ForegroundProperty, "Dim"); open = null; continue; }
            if (ListItem().Match(line) is { Success: true } m)
            {
                double left = 22 + 10 * m.Groups["in"].Length; var mark = m.Groups["x"].Success ? m.Groups["x"].Value == " " ? "\u2610  " : "\u2611  " : m.Groups["n"].Success ? m.Groups["n"].Value + ".  " : "•  ";
                open = Add(mark + m.Groups["t"].Value, new(left, 2, 0, 2)); open.TextIndent = -16; continue;
            }
            // Las líneas seguidas son un mismo párrafo; dos espacios al final lo parten.
            if (open is null) open = Add(line, new(0, 4, 0, 6)); else { if (i > 0 && lines[i - 1].EndsWith("  ")) open.Inlines.Add(new LineBreak()); else open.Inlines.Add(new Run(" ")); Fill(open.Inlines, t); }
        }
        return doc;
    }

    static Table Grid(string[] lines)
    {
        var table = new Table { CellSpacing = 0, Margin = new(0, 8, 0, 10) }; var rows = new TableRowGroup(); table.RowGroups.Add(rows);
        for (int i = 0; i < lines.Length; i++)
        {
            var row = new TableRow(); if (i == 0) { row.FontWeight = FontWeights.SemiBold; row.SetResourceReference(TextElement.BackgroundProperty, "Raised"); }
            foreach (var cell in lines[i].Trim().Trim('|').Split('|')) { var p = new Paragraph { Margin = new(0) }; Fill(p.Inlines, cell.Trim()); var c = new TableCell(p) { Padding = new(10, 6, 10, 6), BorderThickness = new(0, 0, 0, 1) }; c.SetResourceReference(TableCell.BorderBrushProperty, "Line"); row.Cells.Add(c); }
            rows.Rows.Add(row);
        }
        for (int i = 0; i < rows.Rows.Max(r => r.Cells.Count); i++) table.Columns.Add(new()); return table;
    }
}
