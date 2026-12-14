using System.Collections;
using System.Net;
using System.Text;

namespace Tabormat.Application.Services;

/// <summary>
/// HTML e-mailů (B-002). <see cref="Encode"/> escapuje hodnoty vkládané do HTML (text i atribut v uvozovkách),
/// <see cref="Sanitize"/> čistí HTML, které je HTML záměrně, ale napsal ho uživatel (šablona pořadatele v HTML režimu,
/// tělo hromadného e-mailu). Sanitizace je allow-list: povolené tagy a atributy projdou, ostatní tagy zmizí (jejich text
/// zůstane), elementy jako script, style nebo iframe zmizí i s obsahem, komentáře také. Odkazy jen http(s), mailto
/// a tel, obrázky jen http(s) (editor šablon je textové pole, data: URL nepotřebuje), adresa, která začíná zpětným
/// lomítkem (<c>\</c>, <c>/\</c>, <c>\/</c>), se zahodí (prohlížeč ji čte jako <c>//</c>, tedy jako jiný web), styly
/// bez url(), expression() a escape sekvencí.
/// <para>
/// Čtení je lineární v délce vstupu, i když ho staví někdo, kdo chce spotřebovat procesor (tisíce značek bez konce, <c>"&lt;a"</c>
/// a <c>"&lt;a x='"</c> opakované stotisíckrát): jméno značky má mez (<see cref="MaxTagNameLength"/>), čtení atributů si pamatuje
/// místa, odkud už jednou došlo na konec vstupu, a celková práce zbytečně vynaložená na značky bez konce má strop (<see cref="ScanState"/>);
/// po jeho vyčerpání je zbytek vstupu text, takže doba nezávisí na tvaru vstupu.
/// </para>
/// </summary>
public static class EmailHtml
{
    /// <summary>
    /// The longest tag name read as a name (the longest real one has 10 characters). A longer run of name characters after a <c>&lt;</c> is
    /// text: a name that goes on has no use, and reading it to its end from every <c>&lt;</c> inside it would cost the length of the input
    /// each time.
    /// </summary>
    private const int MaxTagNameLength = 64;

    /// <summary>How many times the length of the input the reads of tags without an end may go over it in all (see <see cref="ScanState"/>).</summary>
    private const int WastedScanFactor = 16;

    /// <summary>What the budget of wasted reading has besides <see cref="WastedScanFactor"/> times the length, so a short text never runs out of it.</summary>
    private const int WastedScanBase = 64 * 1024;

    private static readonly HashSet<string> AllowedTags = new(StringComparer.Ordinal)
    {
        "html", "head", "body", "meta", "title",
        "table", "thead", "tbody", "tfoot", "tr", "td", "th", "caption", "colgroup", "col",
        "div", "span", "p", "br", "hr", "h1", "h2", "h3", "h4", "h5", "h6",
        "strong", "b", "em", "i", "u", "s", "small", "sub", "sup", "font", "center",
        "ul", "ol", "li", "blockquote", "pre", "code", "a", "img"
    };

    // Removed together with everything inside them: scripts, styles, embedded documents and raw-text elements.
    private static readonly HashSet<string> DroppedWithContent = new(StringComparer.Ordinal)
    {
        "script", "style", "iframe", "frame", "frameset", "object", "embed", "applet", "svg", "math",
        "noscript", "noembed", "noframes", "template", "textarea", "select", "xmp", "plaintext"
    };

    private static readonly HashSet<string> CommonAttributes = new(StringComparer.Ordinal)
    {
        "style", "class", "align", "valign", "width", "height", "bgcolor", "border", "cellpadding", "cellspacing",
        "colspan", "rowspan", "title", "dir", "lang", "role", "color", "face", "size"
    };

    private static readonly Dictionary<string, HashSet<string>> TagAttributes = new(StringComparer.Ordinal)
    {
        ["a"] = new(StringComparer.Ordinal) { "href", "target", "name" },
        ["img"] = new(StringComparer.Ordinal) { "src", "alt" },
        ["meta"] = new(StringComparer.Ordinal) { "charset", "name", "content" }
    };

    private static readonly string[] LinkSchemes = ["http", "https", "mailto", "tel"];
    private static readonly string[] ImageSchemes = ["http", "https"];

    // CSS that can load or run something (url(), IE expression()/behavior, -moz-binding) or hide it (escapes, comments).
    private static readonly string[] ForbiddenStyleParts =
        ["url(", "expression", "javascript", "vbscript", "@import", "behavior", "binding", "\\", "/*", "<", ">"];

    /// <summary>Escapuje <c>&amp; &lt; &gt; " '</c>; výsledek je bezpečný v textu i v atributu v uvozovkách.</summary>
    public static string Encode(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var output = new StringBuilder(value.Length + 16);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '&': output.Append("&amp;"); break;
                case '<': output.Append("&lt;"); break;
                case '>': output.Append("&gt;"); break;
                case '"': output.Append("&quot;"); break;
                case '\'': output.Append("&#39;"); break;
                default: output.Append(ch); break;
            }
        }

        return output.ToString();
    }

    /// <summary>
    /// Prostý text pořadatele jako HTML e-mailu (tělo hromadného e-mailu, šablona v textovém režimu): escapuje
    /// <c>&amp; &lt; &gt;</c> (uvozovky zůstávají, výsledek je jen obsah elementu) a konce řádků převede na <c>&lt;br&gt;</c>.
    /// </summary>
    public static string TextToHtml(string text)
    {
        var escaped = text
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;");
        return escaped.Replace("\n", "<br>\n");
    }

    /// <summary>Vrátí HTML, ve kterém zůstaly jen povolené tagy a atributy (viz popis třídy).</summary>
    public static string Sanitize(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        var output = new StringBuilder(html.Length);
        var scan = new ScanState(html.Length);
        var position = 0;
        while (position < html.Length)
        {
            var lt = html.IndexOf('<', position);
            if (lt < 0)
            {
                output.Append(html, position, html.Length - position);
                break;
            }

            // Text without '<' cannot start markup and passes as it is.
            output.Append(html, position, lt - position);
            position = ProcessMarkup(html, lt, output, scan);
        }

        return output.ToString();
    }

    // ---- HTML of a received e-mail (D-098) --------------------------------------------------------------------------------------------------

    // The tags a received message keeps: structure and text formatting only. Nothing that loads (img, link, video), embeds, submits (form, input)
    // or styles the page (style, base, meta); the text of a tag that is not here stays, the tag goes.
    private static readonly HashSet<string> InboundAllowedTags = new(StringComparer.Ordinal)
    {
        "table", "thead", "tbody", "tfoot", "tr", "td", "th", "caption", "colgroup", "col",
        "div", "span", "p", "br", "hr", "h1", "h2", "h3", "h4", "h5", "h6",
        "strong", "b", "em", "i", "u", "s", "small", "sub", "sup", "font", "center",
        "ul", "ol", "li", "blockquote", "pre", "code", "a"
    };

    // Dropped with what is inside (the title is not part of the page, and a script or style would otherwise show up as text).
    private static readonly HashSet<string> InboundDroppedWithContent = new(DroppedWithContent, StringComparer.Ordinal) { "title" };

    // No class, id, name, role or target: nothing the sender could use to reach the page around the frame. The style is filtered apart.
    private static readonly HashSet<string> InboundAttributes = new(StringComparer.Ordinal)
    {
        "align", "valign", "width", "height", "bgcolor", "border", "cellpadding", "cellspacing",
        "colspan", "rowspan", "title", "dir", "lang", "color", "face", "size"
    };

    private static readonly string[] InboundLinkSchemes = ["http", "https", "mailto", "tel"];

    private static readonly HashSet<string> InboundStyleProperties = new(StringComparer.Ordinal)
    {
        "color", "background-color", "background", "font", "font-family", "font-size", "font-style", "font-weight", "line-height",
        "text-align", "text-decoration", "text-transform", "text-indent", "vertical-align", "white-space", "letter-spacing", "word-spacing",
        "margin", "margin-top", "margin-right", "margin-bottom", "margin-left",
        "padding", "padding-top", "padding-right", "padding-bottom", "padding-left",
        "border", "border-top", "border-right", "border-bottom", "border-left", "border-color", "border-style", "border-width",
        "border-collapse", "border-spacing", "width", "height", "max-width", "min-width", "list-style-type"
    };

    // The only CSS functions a value may call: colours.
    private static readonly HashSet<string> InboundStyleFunctions = new(StringComparer.Ordinal) { "rgb", "rgba", "hsl", "hsla" };

    private static readonly string[] InboundForbiddenStyleParts =
        ["url", "expression", "javascript", "vbscript", "@", "behavior", "binding", "\\", "/*", "<", ">", "var(", "attr(", "env("];

    private const int InboundStyleValueMaxLength = 120;

    /// <summary>
    /// HTML of a <b>received</b> e-mail for the sandboxed frame of the mailbox (D-098): the strict variant of <see cref="Sanitize"/>, because the
    /// sender is a stranger. Allow-list of structure and text tags; images (remote, <c>cid:</c>, <c>data:</c>) and everything that loads, embeds or
    /// submits are gone; scripts, styles, forms, frames, <c>meta</c>, <c>base</c> and comments are dropped (the first ones with their content);
    /// no event attributes; a style keeps only declarations of known properties with colour functions at most; a link needs an explicit
    /// <c>http</c>, <c>https</c>, <c>mailto</c> or <c>tel</c> address, and always gets <c>target="_blank" rel="noopener noreferrer"</c> of
    /// its own (the sender's values are ignored).
    /// </summary>
    public static string SanitizeInbound(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        var output = new StringBuilder(html.Length);
        var scan = new ScanState(html.Length);
        var position = 0;
        while (position < html.Length)
        {
            var lt = html.IndexOf('<', position);
            if (lt < 0)
            {
                output.Append(html, position, html.Length - position);
                break;
            }

            output.Append(html, position, lt - position);
            position = ProcessInboundMarkup(html, lt, output, scan);
        }

        return output.ToString();
    }

    private static int ProcessInboundMarkup(string html, int start, StringBuilder output, ScanState scan)
    {
        var next = start + 1 < html.Length ? html[start + 1] : '\0';
        if (next == '!')
        {
            // A comment, a doctype, CDATA: none of them is kept.
            return SkipDeclarationOrComment(html, start, new StringBuilder());
        }

        if (next == '?')
        {
            var close = html.IndexOf('>', start);
            return close < 0 ? html.Length : close + 1;
        }

        var isEndTag = next == '/';
        var nameStart = isEndTag ? start + 2 : start + 1;
        if (nameStart >= html.Length || !char.IsAsciiLetter(html[nameStart]))
        {
            output.Append("&lt;");
            return start + 1;
        }

        if (scan.Exhausted || !TryReadTagName(html, nameStart, out var nameEnd))
        {
            output.Append("&lt;");
            return start + 1;
        }

        var name = html[nameStart..nameEnd].ToLowerInvariant();
        if (!TryReadAttributes(html, nameEnd, scan, out var attributes, out var tagEnd))
        {
            output.Append("&lt;");
            return start + 1;
        }

        if (isEndTag)
        {
            if (InboundAllowedTags.Contains(name))
            {
                output.Append("</").Append(name).Append('>');
            }

            return tagEnd;
        }

        if (InboundDroppedWithContent.Contains(name))
        {
            return SkipElementContent(html, tagEnd, name);
        }

        if (InboundAllowedTags.Contains(name))
        {
            WriteInboundStartTag(output, name, attributes);
        }

        return tagEnd;
    }

    private static void WriteInboundStartTag(StringBuilder output, string tag, List<(string Name, string Value)> attributes)
    {
        output.Append('<').Append(tag);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var hasLink = false;
        foreach (var (name, value) in attributes)
        {
            // The first of a repeated attribute counts, as in a browser.
            if (!seen.Add(name))
            {
                continue;
            }

            string? written = null;
            if (name == "style")
            {
                written = FilterInboundStyle(value);
            }
            else if (tag == "a" && name == "href")
            {
                if (IsInboundLink(value))
                {
                    written = value;
                    hasLink = true;
                }
            }
            else if (InboundAttributes.Contains(name))
            {
                written = value;
            }

            if (!string.IsNullOrEmpty(written))
            {
                output.Append(' ').Append(name).Append("=\"").Append(Encode(written)).Append('"');
            }
        }

        if (hasLink)
        {
            output.Append(" target=\"_blank\" rel=\"noopener noreferrer\"");
        }

        output.Append('>');
    }

    // An explicit scheme from the list: no relative address, no "//host" (it would resolve against the frame, and a forged mail has no business there).
    private static bool IsInboundLink(string url)
    {
        // The browser drops tabs and line breaks inside a URL and ignores controls around it, so "java\tscript:" is read as the scheme; removing them first errs safe.
        var compact = new string(url.Where(c => c > ' ' && c != '\u007f').ToArray());
        var colon = compact.IndexOf(':');
        return colon > 0 && InboundLinkSchemes.Contains(compact[..colon].ToLowerInvariant());
    }

    private static string? FilterInboundStyle(string style)
    {
        var kept = new List<string>();
        foreach (var declaration in style.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = declaration.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var property = declaration[..colon].Trim().ToLowerInvariant();
            var value = declaration[(colon + 1)..].Trim();
            if (!InboundStyleProperties.Contains(property) || !IsSafeInboundStyleValue(value))
            {
                continue;
            }

            kept.Add($"{property}:{value}");
        }

        return kept.Count == 0 ? null : string.Join(';', kept);
    }

    private static bool IsSafeInboundStyleValue(string value)
    {
        if (value.Length == 0 || value.Length > InboundStyleValueMaxLength || value.Any(c => char.IsControl(c)))
        {
            return false;
        }

        var lowered = value.ToLowerInvariant();
        if (InboundForbiddenStyleParts.Any(part => lowered.Contains(part, StringComparison.Ordinal)))
        {
            return false;
        }

        // Every function the value calls must be a colour.
        for (var i = lowered.IndexOf('('); i >= 0; i = lowered.IndexOf('(', i + 1))
        {
            var end = i;
            while (end > 0 && (char.IsAsciiLetter(lowered[end - 1]) || lowered[end - 1] == '-'))
            {
                end--;
            }

            if (!InboundStyleFunctions.Contains(lowered[end..i].Trim()))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Zpracuje značku začínající <c>&lt;</c> na pozici <paramref name="start"/>; vrací pozici za ní.</summary>
    private static int ProcessMarkup(string html, int start, StringBuilder output, ScanState scan)
    {
        var next = start + 1 < html.Length ? html[start + 1] : '\0';
        if (next == '!')
        {
            return SkipDeclarationOrComment(html, start, output);
        }

        if (next == '?')
        {
            // Processing instruction (<?xml ...?>): a bogus comment in HTML.
            var close = html.IndexOf('>', start);
            return close < 0 ? html.Length : close + 1;
        }

        var isEndTag = next == '/';
        var nameStart = isEndTag ? start + 2 : start + 1;
        if (nameStart >= html.Length || !char.IsAsciiLetter(html[nameStart]))
        {
            // "a < b": not markup.
            output.Append("&lt;");
            return start + 1;
        }

        if (scan.Exhausted || !TryReadTagName(html, nameStart, out var nameEnd))
        {
            output.Append("&lt;");
            return start + 1;
        }

        var name = html[nameStart..nameEnd].ToLowerInvariant();
        if (!TryReadAttributes(html, nameEnd, scan, out var attributes, out var tagEnd))
        {
            // Unterminated tag: a browser would not create an element either - keep it as text.
            output.Append("&lt;");
            return start + 1;
        }

        if (isEndTag)
        {
            if (AllowedTags.Contains(name))
            {
                output.Append("</").Append(name).Append('>');
            }

            return tagEnd;
        }

        if (DroppedWithContent.Contains(name))
        {
            return SkipElementContent(html, tagEnd, name);
        }

        if (AllowedTags.Contains(name))
        {
            WriteStartTag(output, name, attributes);
        }

        return tagEnd;
    }

    private static int SkipDeclarationOrComment(string html, int start, StringBuilder output)
    {
        if (string.CompareOrdinal(html, start, "<!--", 0, 4) == 0)
        {
            // "<!-->" and "<!--->" close the comment right away.
            foreach (var abruptEnd in new[] { "<!-->", "<!--->" })
            {
                if (string.CompareOrdinal(html, start, abruptEnd, 0, abruptEnd.Length) == 0)
                {
                    return start + abruptEnd.Length;
                }
            }

            var commentEnd = html.IndexOf("-->", start + 4, StringComparison.Ordinal);
            return commentEnd < 0 ? html.Length : commentEnd + 3;
        }

        var close = html.IndexOf('>', start);
        if (close < 0)
        {
            return html.Length;
        }

        // Only the HTML5 doctype is kept (email clients use it to pick the rendering mode); anything else is dropped.
        var parts = html[(start + 2)..close].Split([' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2 &&
            parts[0].Equals("doctype", StringComparison.OrdinalIgnoreCase) &&
            parts[1].Equals("html", StringComparison.OrdinalIgnoreCase))
        {
            output.Append("<!DOCTYPE html>");
        }

        return close + 1;
    }

    /// <summary>
    /// The tag name as an HTML parser reads it: up to whitespace, '/' or '&gt;'. <c>false</c> = it is longer than <see cref="MaxTagNameLength"/>
    /// (or the input ends in it), so the <c>&lt;</c> is text; the scan never goes further than that, whatever follows.
    /// </summary>
    private static bool TryReadTagName(string html, int nameStart, out int nameEnd)
    {
        var limit = Math.Min(html.Length, nameStart + MaxTagNameLength + 1);
        nameEnd = nameStart;
        while (nameEnd < limit && !IsHtmlWhitespace(html[nameEnd]) && html[nameEnd] != '/' && html[nameEnd] != '>')
        {
            nameEnd++;
        }

        return nameEnd - nameStart <= MaxTagNameLength;
    }

    /// <summary>
    /// What the reading of the tags remembers within one sanitized text. A tag without its end (a <c>&gt;</c> outside the quotes) makes the reader
    /// run to the end of the input, and the next <c>&lt;</c> starts the same run again, so <c>n</c> such tags cost <c>n</c> times the length of the
    /// input. Two things keep that from adding up, whatever the input looks like:
    /// <list type="number">
    /// <item>The memory of dead ends. The reader is a state machine whose state at a position between two attributes depends on nothing but
    /// the position, so a read that came through such a position and ran to the end of the input tells the same of every later read that comes
    /// through it: the positions are remembered and a later read stops at the first of them. That makes the usual ways of leaving a tag open
    /// (a stray <c>&lt;</c> in text, an unclosed quote) cost a constant times the length of the input, and keeps the text around them as it was.</item>
    /// <item>A budget. A read can also jump over the places another read starts from (an unquoted value runs to a space or a <c>&gt;</c> that never
    /// comes: <c>"&lt;a/x=y"</c> repeated), where nothing is remembered, and proving every such shape harmless is not something a filter of strangers' mail
    /// should rely on. The characters the reads that found no end went over are counted, and when they come to
    /// <see cref="WastedScanFactor"/> times the length of the input (plus <see cref="WastedScanBase"/>) the rest of the input is text: every
    /// <c>&lt;</c> in it is escaped and nothing is read any more. What is read before the budget is spent is consumed once (the reading goes on
    /// behind the tag), so the whole text costs a constant times its length. Only an input built to waste that much hits it: a message with
    /// a few stray signs never comes near.</item>
    /// </list>
    /// </summary>
    private sealed class ScanState
    {
        private readonly int _length;
        private readonly long _budget;
        private long _spent;
        private BitArray? _runsToTheEnd;

        public ScanState(int length)
        {
            _length = length;
            _budget = (long)WastedScanFactor * length + WastedScanBase;
        }

        /// <summary>The positions the read in hand has passed between two attributes.</summary>
        public List<int> Trail { get; } = [];

        /// <summary>The budget of wasted reading is spent: what is left of the input is text.</summary>
        public bool Exhausted => _spent > _budget;

        public bool RunsToTheEnd(int position) => _runsToTheEnd is { } known && known[position];

        /// <summary>
        /// The read that started at <paramref name="from"/> found no end after going over the input up to <paramref name="reached"/>: it is charged
        /// to the budget, and every position it passed between two attributes runs to the end of the input.
        /// </summary>
        public bool Fail(int from, int reached)
        {
            _spent += reached - from;
            _runsToTheEnd ??= new BitArray(_length + 1);
            foreach (var position in Trail)
            {
                _runsToTheEnd[position] = true;
            }

            return false;
        }
    }

    /// <summary>
    /// Přečte atributy od <paramref name="position"/> po <c>&gt;</c> stejně jako HTML parser (hodnoty dekóduje).
    /// <c>false</c> = značka nemá konec (chybí <c>&gt;</c> nebo uzavírací uvozovka).
    /// </summary>
    private static bool TryReadAttributes(
        string html, int position, ScanState scan, out List<(string Name, string Value)> attributes, out int tagEnd)
    {
        attributes = [];
        tagEnd = -1;
        scan.Trail.Clear();
        var p = position;
        while (true)
        {
            // Here the state is the position alone (see ScanState): a read that ran to the end of the input from p does it again.
            if (scan.RunsToTheEnd(p))
            {
                return scan.Fail(position, p);
            }

            scan.Trail.Add(p);
            while (p < html.Length && (IsHtmlWhitespace(html[p]) || html[p] == '/'))
            {
                p++;
            }

            if (p >= html.Length)
            {
                return scan.Fail(position, html.Length);
            }

            if (html[p] == '>')
            {
                tagEnd = p + 1;
                return true;
            }

            // The first character belongs to the name even if it is '=' (HTML parsing rule).
            var nameStart = p++;
            while (p < html.Length && !IsHtmlWhitespace(html[p]) && html[p] != '/' && html[p] != '>' && html[p] != '=')
            {
                p++;
            }

            var name = html[nameStart..p].ToLowerInvariant();
            while (p < html.Length && IsHtmlWhitespace(html[p]))
            {
                p++;
            }

            var value = string.Empty;
            if (p < html.Length && html[p] == '=')
            {
                p++;
                while (p < html.Length && IsHtmlWhitespace(html[p]))
                {
                    p++;
                }

                if (p >= html.Length)
                {
                    return scan.Fail(position, html.Length);
                }

                if (html[p] is '"' or '\'')
                {
                    var close = html.IndexOf(html[p], p + 1);
                    if (close < 0)
                    {
                        return scan.Fail(position, html.Length);
                    }

                    value = html[(p + 1)..close];
                    p = close + 1;
                }
                else
                {
                    var valueStart = p;
                    while (p < html.Length && !IsHtmlWhitespace(html[p]) && html[p] != '>')
                    {
                        p++;
                    }

                    value = html[valueStart..p];
                }
            }

            attributes.Add((name, WebUtility.HtmlDecode(value)));
        }
    }

    /// <summary>Přeskočí obsah elementu až za jeho koncovou značku (nebo do konce vstupu).</summary>
    private static int SkipElementContent(string html, int from, string name)
    {
        var p = from;
        while (true)
        {
            var close = html.IndexOf("</", p, StringComparison.Ordinal);
            if (close < 0)
            {
                return html.Length;
            }

            var nameEnd = close + 2 + name.Length;
            if (nameEnd <= html.Length &&
                string.Compare(html, close + 2, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0 &&
                (nameEnd == html.Length || IsHtmlWhitespace(html[nameEnd]) || html[nameEnd] is '/' or '>'))
            {
                var gt = html.IndexOf('>', nameEnd);
                return gt < 0 ? html.Length : gt + 1;
            }

            p = close + 2;
        }
    }

    private static void WriteStartTag(StringBuilder output, string tag, List<(string Name, string Value)> attributes)
    {
        output.Append('<').Append(tag);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, value) in attributes)
        {
            // A repeated attribute is ignored by browsers - the first one counts.
            if (!seen.Add(name) || !IsAllowedAttribute(tag, name, value))
            {
                continue;
            }

            var written = name == "style" ? WithoutPositioning(value) : value;
            if (name == "style" && written.Trim().Length == 0)
            {
                continue;
            }

            // The decoded value is checked and written encoded: the browser sees exactly the checked value.
            output.Append(' ').Append(name).Append("=\"").Append(Encode(written)).Append('"');
        }

        output.Append('>');
    }

    // Declarations that take an element out of the flow of the mail (and of a page that shows it, as the editor of the signature does): a text of an
    // organizer must not cover what is around it. Mail clients ignore most of them anyway, so nothing a mail needs is lost.
    private static readonly HashSet<string> PositioningProperties = new(StringComparer.Ordinal)
    {
        "position", "z-index", "top", "left", "right", "bottom", "inset"
    };

    private static string WithoutPositioning(string style) =>
        string.Join(';', style.Split(';').Where(declaration =>
        {
            var property = declaration.Split(':', 2)[0].Trim().ToLowerInvariant();
            return !PositioningProperties.Contains(property) && !property.StartsWith("inset-", StringComparison.Ordinal);
        }));

    private static bool IsAllowedAttribute(string tag, string name, string value)
    {
        if (!CommonAttributes.Contains(name) &&
            !(TagAttributes.TryGetValue(tag, out var tagAttributes) && tagAttributes.Contains(name)))
        {
            return false;
        }

        return name switch
        {
            "href" => IsAllowedUrl(value, LinkSchemes),
            "src" => IsAllowedUrl(value, ImageSchemes),
            "style" => IsSafeStyle(value),
            _ => true
        };
    }

    private static bool IsAllowedUrl(string url, string[] schemes)
    {
        // URL parsers ignore spaces and control characters around the URL and drop tabs and line breaks inside it
        // ("java\tscript:"); removing all of them before reading the scheme errs on the safe side.
        var compact = new string(url.Where(c => c > ' ' && c != '\u007f').ToArray());

        // A browser reads a backslash in front of or after the first slash as a slash, so "/\evil.example" and "\/evil.example" are "//evil.example", an address of another site
        // that is not written like one (and "\\evil.example" is the same); an address that begins like that has no use in a mail and is dropped.
        if (compact.StartsWith('\\') || compact.StartsWith("/\\", StringComparison.Ordinal))
        {
            return false;
        }

        var colon = compact.IndexOf(':');
        if (colon < 0)
        {
            return true; // relative URL
        }

        var delimiter = compact.IndexOfAny(['/', '?', '#']);
        if (delimiter >= 0 && delimiter < colon)
        {
            return true; // the colon is in the path or query of a relative URL
        }

        return schemes.Contains(compact[..colon].ToLowerInvariant());
    }

    private static bool IsSafeStyle(string style)
    {
        var lowered = style.ToLowerInvariant();
        return !ForbiddenStyleParts.Any(part => lowered.Contains(part, StringComparison.Ordinal));
    }

    private static bool IsHtmlWhitespace(char ch) => ch is ' ' or '\t' or '\n' or '\r' or '\f';
}
