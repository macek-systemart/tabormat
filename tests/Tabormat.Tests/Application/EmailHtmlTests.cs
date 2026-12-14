using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Tests.Application;

/// <summary>
/// B-002: escapování hodnot a allow-list sanitizace HTML, které do e-mailů píše pořadatel (šablony v HTML režimu,
/// tělo hromadného e-mailu).
/// </summary>
[TestFixture]
public class EmailHtmlTests
{
    [TestCase("Jan Novák", "Jan Novák")]
    [TestCase("<b>Jan</b> & \"Petr\" 'Pavel'", "&lt;b&gt;Jan&lt;/b&gt; &amp; &quot;Petr&quot; &#39;Pavel&#39;")]
    [TestCase("&amp;", "&amp;amp;")]
    [TestCase("", "")]
    [TestCase(null, "")]
    public void Encode_EscapesMarkupCharactersOnly(string? value, string expected)
    {
        Assert.That(EmailHtml.Encode(value), Is.EqualTo(expected));
    }

    // Allowed markup passes; tags are lower-cased and attributes written in double quotes.
    [TestCase("<p>Dobrý den, <strong>Jane</strong></p>", "<p>Dobrý den, <strong>Jane</strong></p>")]
    [TestCase("<P CLASS=info>Text</P>", "<p class=\"info\">Text</p>")]
    [TestCase("<br/><br />\n<hr>", "<br><br>\n<hr>")]
    [TestCase("<table role=\"presentation\" cellpadding=\"0\" width=\"100%\"><tr><td valign=top bgcolor='#fff' colspan=\"2\">x</td></tr></table>",
        "<table role=\"presentation\" cellpadding=\"0\" width=\"100%\"><tr><td valign=\"top\" bgcolor=\"#fff\" colspan=\"2\">x</td></tr></table>")]
    [TestCase("<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><title>Tábor</title></head><body></body></html>",
        "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><title>Tábor</title></head><body></body></html>")]
    [TestCase("<div style=\"color:#1e3a5f;padding:12px 24px\">x</div>", "<div style=\"color:#1e3a5f;padding:12px 24px\">x</div>")]
    [TestCase("<p title=\"a&quot;b &amp; c\">x</p>", "<p title=\"a&quot;b &amp; c\">x</p>")]
    [TestCase("Tom &amp; Jerry &lt;3", "Tom &amp; Jerry &lt;3")]
    [TestCase("<p>unclosed <b>bold", "<p>unclosed <b>bold")]
    public void Sanitize_AllowedMarkup_IsKept(string html, string expected)
    {
        Assert.That(EmailHtml.Sanitize(html), Is.EqualTo(expected));
    }

    [TestCase("<a href=\"https://example.com/?a=1&amp;b=2\">x</a>", "<a href=\"https://example.com/?a=1&amp;b=2\">x</a>")]
    [TestCase("<a href=\"HTTP://example.com\" target=\"_blank\">x</a>", "<a href=\"HTTP://example.com\" target=\"_blank\">x</a>")]
    [TestCase("<a href=\"mailto:info@tabory.cz\">x</a>", "<a href=\"mailto:info@tabory.cz\">x</a>")]
    [TestCase("<a href=\"tel:+420123456789\">x</a>", "<a href=\"tel:+420123456789\">x</a>")]
    [TestCase("<a href=\"/parent/applications?id=1:2\">x</a>", "<a href=\"/parent/applications?id=1:2\">x</a>")]
    [TestCase("<img src=\"https://example.com/logo.png\" alt=\"Logo\" width=\"120\">", "<img src=\"https://example.com/logo.png\" alt=\"Logo\" width=\"120\">")]
    public void Sanitize_SafeUrls_AreKept(string html, string expected)
    {
        Assert.That(EmailHtml.Sanitize(html), Is.EqualTo(expected));
    }

    [TestCase("<a href=\"javascript:alert(1)\">x</a>")]
    [TestCase("<a href=javascript:alert(1)>x</a>")]
    [TestCase("<a href=\"JaVaScRiPt:alert(1)\">x</a>")]
    [TestCase("<a href=\" javascript:alert(1)\">x</a>")]
    [TestCase("<a href=\"java\tscript:alert(1)\">x</a>")]
    [TestCase("<a href=\"java\nscript:alert(1)\">x</a>")]
    [TestCase("<a href=\"java\0script:alert(1)\">x</a>")]
    [TestCase("<a href=\"&#106;avascript:alert(1)\">x</a>")]
    [TestCase("<a href=\"&#x6A;avascript&#58;alert(1)\">x</a>")]
    [TestCase("<a href=\"java&#115;cript:alert(1)\">x</a>")]
    [TestCase("<a href=\"vbscript:msgbox(1)\">x</a>")]
    [TestCase("<a href=\"data:text/html,<script>alert(1)</script>\">x</a>")]
    [TestCase("<a href=\"file:///etc/passwd\">x</a>")]
    public void Sanitize_DangerousLink_LosesTheHref(string html)
    {
        Assert.That(EmailHtml.Sanitize(html), Is.EqualTo("<a>x</a>"));
    }

    [Test]
    public void Sanitize_EntityTheDecoderDoesNotKnow_IsNeverDecodedByTheBrowserEither()
    {
        // "&colon;" is an HTML5 entity WebUtility does not decode. The value is re-encoded, so the browser sees the
        // literal text "javascript&colon;alert(1)" - a relative URL, not a javascript: one.
        Assert.That(EmailHtml.Sanitize("<a href=\"javascript&colon;alert(1)\">x</a>"),
            Is.EqualTo("<a href=\"javascript&amp;colon;alert(1)\">x</a>"));
    }

    [TestCase("<img src=\"data:image/png;base64,AAAA\" alt=\"Logo\">", "<img alt=\"Logo\">")]
    [TestCase("<img src=\"javascript:alert(1)\">", "<img>")]
    [TestCase("<img src=x onerror=alert(1)>", "<img src=\"x\">")]
    [TestCase("<img src=\"mailto:a@b.cz\">", "<img>")]
    public void Sanitize_DangerousImageSource_IsRemoved(string html, string expected)
    {
        Assert.That(EmailHtml.Sanitize(html), Is.EqualTo(expected));
    }

    [TestCase("<p onclick=\"alert(1)\">x</p>", "<p>x</p>")]
    [TestCase("<p ONMOUSEOVER=alert(1) class=a>x</p>", "<p class=\"a\">x</p>")]
    [TestCase("<a/href=\"javascript:alert(1)\"/onclick=alert(2)>x</a>", "<a>x</a>")]
    [TestCase("<p id=\"x\" data-x=\"1\" formaction=\"https://evil.example\">x</p>", "<p>x</p>")]
    [TestCase("<a href=\"https://example.com\" href=\"javascript:alert(1)\">x</a>", "<a href=\"https://example.com\">x</a>")]
    [TestCase("<a href=\"javascript:alert(1)\" href=\"https://example.com\">x</a>", "<a>x</a>")]
    [TestCase("<meta http-equiv=\"refresh\" content=\"0;url=https://evil.example\">", "<meta content=\"0;url=https://evil.example\">")]
    public void Sanitize_DisallowedAttributes_AreRemoved(string html, string expected)
    {
        Assert.That(EmailHtml.Sanitize(html), Is.EqualTo(expected));
    }

    [TestCase("<div style=\"background:url(https://tracker.example/p.gif)\">x</div>")]
    [TestCase("<div style=\"background:URL(javascript:alert(1))\">x</div>")]
    [TestCase("<div style=\"width:expression(alert(1))\">x</div>")]
    [TestCase("<div style=\"behavior:url(x.htc)\">x</div>")]
    [TestCase("<div style=\"-moz-binding:url(x.xml#xss)\">x</div>")]
    [TestCase("<div style=\"x:\\75rl(javascript:alert(1))\">x</div>")]
    [TestCase("<div style=\"width:expr/**/ession(alert(1))\">x</div>")]
    [TestCase("<div style=\"@import 'https://evil.example/x.css'\">x</div>")]
    public void Sanitize_DangerousStyle_IsRemoved(string html)
    {
        Assert.That(EmailHtml.Sanitize(html), Is.EqualTo("<div>x</div>"));
    }

    // A text of an organizer must not take itself out of the flow and cover what is around it (the signature is shown in the editor and in the inbox too).
    [TestCase("<div style=\"position:fixed;top:0;left:0;color:red\">x</div>", "<div style=\"color:red\">x</div>")]
    [TestCase("<div style=\"color:red;POSITION: absolute;Z-Index:9999\">x</div>", "<div style=\"color:red\">x</div>")]
    [TestCase("<div style=\"inset:0\">x</div>", "<div>x</div>")]
    [TestCase("<div style=\"right:0;bottom:0\">x</div>", "<div>x</div>")]
    [TestCase("<div style=\"inset-inline-start:0;margin:0\">x</div>", "<div style=\"margin:0\">x</div>")]
    [TestCase("<div style=\"position:sticky\">x</div>", "<div>x</div>")]
    // The browser reads the property however it is spelled: a space before the colon, a tab or a line break before the property, and a character written as an entity.
    [TestCase("<div style=\"position :fixed;color:red\">x</div>", "<div style=\"color:red\">x</div>")]
    [TestCase("<div style=\"color:red;\tposition:fixed\">x</div>", "<div style=\"color:red\">x</div>")]
    [TestCase("<div style=\"\tposition\t: fixed;color:red\">x</div>", "<div style=\"color:red\">x</div>")]
    [TestCase("<div style=\"color:red;\nposition:fixed\">x</div>", "<div style=\"color:red\">x</div>")]
    [TestCase("<div style=\"&#112;osition:fixed;color:red\">x</div>", "<div style=\"color:red\">x</div>")]
    [TestCase("<div style=\"color:red;&#x70;osition:fixed\">x</div>", "<div style=\"color:red\">x</div>")]
    [TestCase("<div style=\"color:red;position:fixed !important\">x</div>", "<div style=\"color:red\">x</div>")]
    public void Sanitize_PositioningStyle_IsRemoved_AndTheRestOfTheStyleStays(string html, string expected)
    {
        Assert.That(EmailHtml.Sanitize(html), Is.EqualTo(expected));
    }

    // A comment or an escape that would hide the property from the filter makes the whole style unsafe before the filter is reached.
    [TestCase("<div style=\"/**/position:fixed;color:red\">x</div>")]
    [TestCase("<div style=\"po/**/sition:fixed\">x</div>")]
    [TestCase("<div style=\"pos\\69tion:fixed;color:red\">x</div>")]
    public void Sanitize_HiddenPositioning_LosesTheWholeStyle(string html)
    {
        Assert.That(EmailHtml.Sanitize(html), Is.EqualTo("<div>x</div>"));
    }

    // Properties that only END in the name of a positioning one are layout the mails need.
    [TestCase("<td style=\"padding-top:4px;margin-left:12px;border-left:3px solid #1e3a5f;text-align:left\">x</td>")]
    [TestCase("<td style=\"padding-left:12px\">x</td>")]
    [TestCase("<p style=\"text-align: left\">x</p>")]
    [TestCase("<img src=\"https://api.example.cz/logo\" style=\"float:left\" alt=\"Logo\">")]
    [TestCase("<td style=\"background-position:left top\">x</td>")]
    [TestCase("<td style=\"border-top-left-radius:4px\">x</td>")]
    [TestCase("<ul style=\"list-style-position:inside\"><li>x</li></ul>")]
    [TestCase("<td style=\"margin-right:8px;padding-bottom:2px;border-bottom:1px solid #d1d5db\">x</td>")]
    public void Sanitize_StyleWithPropertiesThatMerelyContainAPositioningName_IsKept(string html)
    {
        Assert.That(EmailHtml.Sanitize(html), Is.EqualTo(html));
    }

    [TestCase("<script>alert(1)</script>ok")]
    [TestCase("<SCRIPT type=\"text/javascript\">alert('</p>')</SCRIPT >ok")]
    [TestCase("<style>body{background:url(javascript:alert(1))}</style>ok")]
    [TestCase("<iframe src=\"https://evil.example\">vnitřek</iframe>ok")]
    [TestCase("<svg onload=alert(1)><script>alert(1)</script></svg>ok")]
    [TestCase("<math><mi>x</mi></math>ok")]
    [TestCase("<object data=\"x.swf\"><embed src=\"x.swf\"></object>ok")]
    [TestCase("<textarea><img src=x onerror=alert(1)></textarea>ok")]
    [TestCase("<!-- <script>alert(1)</script> -->ok")]
    [TestCase("<!--[if mso]><p>Outlook</p><![endif]-->ok")]
    [TestCase("<!-->ok")]
    [TestCase("<?xml version=\"1.0\"?>ok")]
    [TestCase("<!ENTITY x \"y\">ok")]
    public void Sanitize_DangerousElementsAndComments_AreRemovedWithTheirContent(string html)
    {
        Assert.That(EmailHtml.Sanitize(html), Is.EqualTo("ok"));
    }

    [Test]
    public void Sanitize_RawTextElementEndingInsideAnAttribute_EndsWhereTheBrowserEndsIt()
    {
        // mXSS: a browser ends <noscript> at the first "</noscript>", even inside a quoted attribute; the <img> after
        // it becomes a real element. The sanitizer reads it the same way, so its onerror handler is removed.
        Assert.That(EmailHtml.Sanitize("<noscript><p title=\"</noscript><img src=x onerror=alert(1)>\"></noscript>ok"),
            Is.EqualTo("<img src=\"x\">\">ok"));
    }

    [TestCase("<form action=\"https://evil.example\"><input name=\"heslo\"><button>Odeslat</button></form>", "Odeslat")]
    [TestCase("<base href=\"https://evil.example/\"><link rel=\"stylesheet\" href=\"x.css\">ok", "ok")]
    [TestCase("<o:p>Word</o:p>", "Word")]
    [TestCase("<scr<script>ipt>alert(1)</script>", "ipt>alert(1)")]
    [TestCase("<custom-element onclick=alert(1)>text</custom-element>", "text")]
    public void Sanitize_DisallowedTags_AreRemovedButTheirTextKept(string html, string expected)
    {
        Assert.That(EmailHtml.Sanitize(html), Is.EqualTo(expected));
    }

    [TestCase("a < b > c", "a &lt; b > c")]
    [TestCase("<3 tábory", "&lt;3 tábory")]
    [TestCase("x <", "x &lt;")]
    [TestCase("<<script>alert(1)</script>p>", "&lt;p>")]
    [TestCase("<a href=\"https://example.com\" title=\"unterminated>text", "&lt;a href=\"https://example.com\" title=\"unterminated>text")]
    [TestCase("<p class=x", "&lt;p class=x")]
    [TestCase("</ p>text", "&lt;/ p>text")]
    public void Sanitize_TextThatIsNotMarkup_StaysText(string html, string expected)
    {
        Assert.That(EmailHtml.Sanitize(html), Is.EqualTo(expected));
    }

    [Test]
    public void Sanitize_IsIdempotent()
    {
        const string html = "<P CLASS=x onclick=y>Tom &amp; Jerry <a href='https://e.cz/?a=1&b=2'>odkaz</a><script>x</script> a < b</P>";

        var once = EmailHtml.Sanitize(html);

        Assert.That(once, Is.EqualTo("<p class=\"x\">Tom &amp; Jerry <a href=\"https://e.cz/?a=1&amp;b=2\">odkaz</a> a &lt; b</p>"));
        Assert.That(EmailHtml.Sanitize(once), Is.EqualTo(once));
    }

    [Test]
    public void Sanitize_SeededSystemTemplates_StayUnchanged()
    {
        // An organizer who switches a template to HTML mode starts from the system template's markup: the allow-list
        // must keep all of it (layout tables, inline styles, links built from variables).
        var options = new DbContextOptionsBuilder<TabormatDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        using var context = new TabormatDbContext(options);
        var seeds = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(EmailTemplate))!.GetSeedData().ToList();

        Assert.That(seeds, Has.Count.EqualTo(25));
        Assert.Multiple(() =>
        {
            foreach (var seed in seeds)
            {
                var body = (string)seed[nameof(EmailTemplate.Body)]!;
                Assert.That(EmailHtml.Sanitize(body), Is.EqualTo(body), (string)seed[nameof(EmailTemplate.Code)]!);
            }
        });
    }

    [TestCase("", "")]
    [TestCase(null, "")]
    public void Sanitize_Empty_ReturnsEmpty(string? html, string expected)
    {
        Assert.That(EmailHtml.Sanitize(html), Is.EqualTo(expected));
    }
}
