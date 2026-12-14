using System.Net;
using System.Text.RegularExpressions;

namespace Tabormat.Api.Mcp.Proposals;

/// <summary>
/// What the preview of a proposal needs to know about the HTML a parent would receive (D-123; the preconditions N1, N5 and N6 of the third review of M3, B-414). It reads the HTML <b>the way the
/// application keeps it</b>: <see cref="Tabormat.Application.Services.EmailHtml.Sanitize"/> has already parsed it (so the tags, the attributes and their quotes are the ones the sanitizer
/// settled, not the ones the writer meant), and the value of an attribute is decoded <b>once</b>, as a browser does, so <c>href="https://tabory.example.cz&amp;quot;@evil.top/x"</c> is the address
/// <c>https://tabory.example.cz"@evil.top/x</c> (host evil.top) and not what a text that was decoded as a whole would suggest.
/// </summary>
public static partial class McpProposalHtmlReader
{
    /// <summary>One attribute of a tag, the value decoded once.</summary>
    public readonly record struct Attribute(string Tag, string Name, string Value);

    /// <summary>One tag with its attributes; the colour of the text and the one behind it have to be read from the same tag.</summary>
    public readonly record struct Tag(string Name, IReadOnlyList<Attribute> Attributes);

    // The sanitizer writes an attribute as name="value" with the value encoded (quotes as &quot;), and a tag never holds a literal ">" inside a quoted value it kept.
    [GeneratedRegex("""<(?<tag>[a-zA-Z][a-zA-Z0-9]{0,15})(?<attrs>(?:\s+[a-zA-Z][a-zA-Z0-9_:-]*(?:\s*=\s*(?:"[^"]*"|'[^']*'))?)*)\s*/?>""", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex TagPattern();

    [GeneratedRegex("""(?<name>[a-zA-Z][a-zA-Z0-9_:-]*)(?:\s*=\s*(?:"(?<v>[^"]*)"|'(?<v>[^']*)'))?""", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex AttributePattern();

    // A declaration of a style: a property, a colon, a value up to the next semicolon.
    private static readonly char[] DeclarationSeparator = [';'];

    /// <summary>The tags of the (already cleaned) HTML with their attributes, each value decoded once.</summary>
    public static IEnumerable<Tag> TagsOf(string cleanedHtml)
    {
        foreach (Match tag in TagPattern().Matches(cleanedHtml))
        {
            var name = tag.Groups["tag"].Value.ToLowerInvariant();
            var attributes = new List<Attribute>();
            foreach (Match attribute in AttributePattern().Matches(tag.Groups["attrs"].Value))
            {
                var value = attribute.Groups["v"].Success ? WebUtility.HtmlDecode(attribute.Groups["v"].Value) : string.Empty;
                attributes.Add(new Attribute(name, attribute.Groups["name"].Value.ToLowerInvariant(), value));
            }

            yield return new Tag(name, attributes);
        }
    }

    /// <summary>The attributes of every tag of the (already cleaned) HTML, each value decoded once.</summary>
    public static IEnumerable<Attribute> AttributesOf(string cleanedHtml) => TagsOf(cleanedHtml).SelectMany(tag => tag.Attributes);

    // Properties of a style a text of formatting needs, and the values they may take (keywords, numbers with a unit, colours); anything else is a finding.
    private static readonly HashSet<string> StyleProperties = new(StringComparer.Ordinal)
    {
        "color", "background-color", "font-weight", "font-style", "font-size", "font-family", "line-height", "text-align", "text-decoration", "vertical-align", "width", "height",
        "max-width", "min-width", "list-style-type", "margin", "margin-top", "margin-right", "margin-bottom", "margin-left", "padding", "padding-top", "padding-right",
        "padding-bottom", "padding-left", "border", "border-top", "border-right", "border-bottom", "border-left", "border-color", "border-style", "border-width", "border-collapse",
    };

    // The properties whose value is a fixed set of words: an extra word is a finding (a colour or an address rides on text-decoration, a second family on font-weight).
    private static readonly Dictionary<string, HashSet<string>> KeywordProperties = new(StringComparer.Ordinal)
    {
        ["text-decoration"] = new(StringComparer.Ordinal) { "underline", "line-through", "none" },
        ["font-style"] = new(StringComparer.Ordinal) { "italic", "normal", "oblique" },
        ["font-weight"] = new(StringComparer.Ordinal) { "bold", "normal", "bolder", "lighter", "100", "200", "300", "400", "500", "600", "700", "800", "900" },
    };

    // The families an editor or a mail client offers; any other one (a symbol font turns the letters of a text into pictures) is a finding.
    private static readonly HashSet<string> CommonFamilies = new(StringComparer.Ordinal)
    {
        "arial", "helvetica", "helvetica neue", "verdana", "tahoma", "trebuchet ms", "times new roman", "times", "georgia", "garamond", "palatino", "courier new", "courier",
        "monospace", "sans-serif", "serif", "system-ui", "-apple-system", "segoe ui", "roboto", "open sans", "calibri", "cambria", "lucida sans", "inter", "inherit",
    };

    private static readonly HashSet<string> SizeKeywords = new(StringComparer.Ordinal)
    {
        "xx-small", "x-small", "small", "medium", "large", "x-large", "xx-large", "smaller", "larger", "inherit",
    };

    [GeneratedRegex(@"^[#a-z0-9%.,()\s-]+$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex PlainValuePattern();

    [GeneratedRegex(@"^(?<number>[0-9]*\.?[0-9]+)\s*(?<unit>[a-z%]*)$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex SizePattern();

    [GeneratedRegex(@"^#(?<h>[0-9a-f]{3}|[0-9a-f]{6})$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex HexColorPattern();

    [GeneratedRegex(@"^rgba?\(\s*(?<r>[0-9]{1,3})\s*,\s*(?<g>[0-9]{1,3})\s*,\s*(?<b>[0-9]{1,3})\s*(?:,\s*(?<a>[0-9]*\.?[0-9]+)\s*)?\)$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex RgbColorPattern();

    private readonly record struct Rgb(int Red, int Green, int Blue, double Alpha);

    /// <summary>
    /// The declarations of the styles of the (already cleaned) HTML that a text of formatting does not need, each as <c>property:value</c> in a normal form: a property outside the short list,
    /// a value that is not made of plain characters (a quote, an equal sign or a colon in it is how a declaration hides inside another), a word outside the keywords of <c>text-decoration</c>,
    /// <c>font-style</c> and <c>font-weight</c>, and a font size of nothing. A direction (<c>unicode-bidi</c>, <c>direction</c>) is among them whatever its value, and so is the attribute <c>dir</c>
    /// (as <c>dir:value</c>). With the same declaration in the text it replaces the count of it must not grow, so it is a list, one entry for every occurrence.
    /// </summary>
    public static IReadOnlyList<string> UnusualStylesOf(string cleanedHtml)
    {
        var found = new List<string>();
        foreach (var tag in TagsOf(cleanedHtml))
        {
            string? color = null;
            string? background = null;
            foreach (var attribute in tag.Attributes)
            {
                switch (attribute.Name)
                {
                    case "dir":
                        found.Add("dir:" + attribute.Value.Trim().ToLowerInvariant());
                        break;
                    case "color":
                        color = attribute.Value.Trim().ToLowerInvariant();
                        break;
                    case "bgcolor":
                        background = attribute.Value.Trim().ToLowerInvariant();
                        break;
                    case "size" when tag.Name == "font" && !IsPlainFontTagSize(attribute.Value):
                        found.Add("size:" + attribute.Value.Trim().ToLowerInvariant());
                        break;
                    case "face" when tag.Name == "font" && !AreCommonFamilies(attribute.Value.Trim().ToLowerInvariant()):
                        found.Add("face:" + attribute.Value.Trim().ToLowerInvariant());
                        break;
                    case "style":
                        foreach (var declaration in attribute.Value.Split(DeclarationSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        {
                            var colon = declaration.IndexOf(':', StringComparison.Ordinal);
                            var property = (colon < 0 ? declaration : declaration[..colon]).Trim().ToLowerInvariant();
                            var value = colon < 0 ? string.Empty : declaration[(colon + 1)..].Trim().ToLowerInvariant();
                            if (property == "color")
                            {
                                color = value;
                            }
                            else if (property == "background-color")
                            {
                                background = value;
                            }

                            if (IsUnusual(property, value))
                            {
                                found.Add(property + ":" + value);
                            }
                        }

                        break;
                }
            }

            if (HiddenColorOf(color, background) is { } hidden)
            {
                found.Add(hidden);
            }
        }

        return found;
    }

    // A size of a font tag is 1 to 7; anything else (0, a minus, a word) is a size the editor does not offer.
    private static bool IsPlainFontTagSize(string value) => value.Trim() is [>= '1' and <= '7'];

    private static bool AreCommonFamilies(string families) =>
        families.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).All(f => CommonFamilies.Contains(f.Trim('\'', '"').Trim()));

    /// <summary>A size a reader can read: a keyword, or a number with a unit and a floor under it (8 px, 6 pt, 0.5 em, 50 %). A unit that scales with the screen, a calculation or nothing at all is not one.</summary>
    private static bool IsReadableSize(string value)
    {
        if (SizeKeywords.Contains(value))
        {
            return true;
        }

        if (SizePattern().Match(value) is not { Success: true } size
            || !decimal.TryParse(size.Groups["number"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number))
        {
            return false;
        }

        return size.Groups["unit"].Value switch
        {
            "" => number > 0,
            "px" => number >= 8,
            "pt" => number >= 6,
            "em" or "rem" => number >= 0.5m,
            "%" => number >= 50,
            _ => false,
        };
    }

    /// <summary>
    /// The colour of a text that its reader cannot tell from the page, as <c>color:text/background</c>: white or almost white where the tag names no background, the same colour as the background (within
    /// a few steps of every channel), a colour with no opacity. A colour that is none of the forms the editor and the layouts write (a word other than white or transparent, a percentage) is left alone.
    /// </summary>
    private static string? HiddenColorOf(string? color, string? background)
    {
        if (ParseColor(color) is not { } text)
        {
            return null;
        }

        var behind = ParseColor(background);
        var hidden = text.Alpha <= 0.2
            || (behind is { } page ? Math.Max(Math.Abs(text.Red - page.Red), Math.Max(Math.Abs(text.Green - page.Green), Math.Abs(text.Blue - page.Blue))) <= 20
                : string.IsNullOrEmpty(background) && text is { Red: >= 240, Green: >= 240, Blue: >= 240 });
        return hidden ? $"color:{color}/{(string.IsNullOrEmpty(background) ? "default" : background)}" : null;
    }

    private static Rgb? ParseColor(string? value)
    {
        value = value?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        switch (value)
        {
            case "white": return new Rgb(255, 255, 255, 1);
            case "black": return new Rgb(0, 0, 0, 1);
            case "transparent": return new Rgb(0, 0, 0, 0);
        }

        if (HexColorPattern().Match(value) is { Success: true } hex)
        {
            var digits = hex.Groups["h"].Value;
            if (digits.Length == 3)
            {
                digits = string.Concat(digits.Select(c => $"{c}{c}"));
            }

            return new Rgb(Convert.ToInt32(digits[..2], 16), Convert.ToInt32(digits[2..4], 16), Convert.ToInt32(digits[4..], 16), 1);
        }

        if (RgbColorPattern().Match(value) is { Success: true } rgb)
        {
            var alpha = rgb.Groups["a"].Success
                && double.TryParse(rgb.Groups["a"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : 1;
            return new Rgb(int.Parse(rgb.Groups["r"].Value, System.Globalization.CultureInfo.InvariantCulture), int.Parse(rgb.Groups["g"].Value, System.Globalization.CultureInfo.InvariantCulture),
                int.Parse(rgb.Groups["b"].Value, System.Globalization.CultureInfo.InvariantCulture), alpha);
        }

        return null;
    }

    private static bool IsUnusual(string property, string value)
    {
        if (!StyleProperties.Contains(property) || value.Length == 0 || !PlainValuePattern().IsMatch(value))
        {
            return true;
        }

        if (KeywordProperties.TryGetValue(property, out var words))
        {
            return value.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Any(word => !words.Contains(word));
        }

        // A size under the floor, or one that scales with the screen, is a text hardly anybody reads; a family outside the common ones can turn the letters into symbols.
        return property switch
        {
            "font-size" => !IsReadableSize(value),
            "font-family" => !AreCommonFamilies(value),
            _ => false,
        };
    }

    /// <summary>
    /// The addresses of the links and images of the (already cleaned) HTML that a reader could be sent to a place the text does not name: after one decoding, a value that is not empty, an
    /// anchor of the page, a <c>mailto:</c>, a <c>tel:</c> or an absolute <c>http</c> or <c>https</c> address without a user name in it. A value that reads as something else (a relative path that a
    /// browser takes for another host, a user name that hides the host behind it, another scheme) is returned as it is.
    /// </summary>
    public static IEnumerable<string> UnclearAddressesOf(string cleanedHtml)
    {
        foreach (var attribute in AttributesOf(cleanedHtml).Where(a => a.Name is "href" or "src"))
        {
            var value = attribute.Value.Trim();
            if (value.Length == 0 || value.StartsWith('#') || value.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || value.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0 && !value.Contains('\\', StringComparison.Ordinal)
                && value.Contains("://", StringComparison.Ordinal))
            {
                continue;
            }

            yield return value;
        }
    }

    /// <summary>The absolute addresses (<c>http</c>, <c>https</c>) of the links and images of the (already cleaned) HTML, each after one decoding; what <see cref="UnclearAddressesOf"/> returns is not among them.</summary>
    public static IEnumerable<Uri> AddressesOf(string cleanedHtml)
    {
        foreach (var attribute in AttributesOf(cleanedHtml).Where(a => a.Name is "href" or "src"))
        {
            if (Uri.TryCreate(attribute.Value.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            {
                yield return uri;
            }
        }
    }
}
