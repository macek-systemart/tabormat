using System.Text.RegularExpressions;
using Tabormat.Application.Services;

namespace Tabormat.Tests.Application;

/// <summary>
/// E3a (D-098): <see cref="EmailHtml.SanitizeInbound"/> for the HTML of a received e-mail. The sender is a stranger, so the allow-list is
/// stricter than the one of the organizer's own HTML (<see cref="EmailHtml.Sanitize"/>): no image, no style element, no id or class, links only
/// with an explicit scheme and always with a <c>target</c> and <c>rel</c> of ours, and a style keeps only known properties.
/// </summary>
[TestFixture]
public class EmailHtmlInboundTests
{
    [TestCase("<p>Dobrý den, <strong>Jane</strong></p>", "<p>Dobrý den, <strong>Jane</strong></p>")]
    [TestCase("<P>Text</P>", "<p>Text</p>")]
    [TestCase("<br/><br />\n<hr>", "<br><br>\n<hr>")]
    [TestCase("<ul><li>a</li><li>b</li></ul><blockquote>citace</blockquote><pre>x  y</pre>", "<ul><li>a</li><li>b</li></ul><blockquote>citace</blockquote><pre>x  y</pre>")]
    [TestCase("<table cellpadding=\"0\" width=\"100%\"><tr><td valign=top bgcolor='#fff' colspan=\"2\">x</td></tr></table>",
        "<table cellpadding=\"0\" width=\"100%\"><tr><td valign=\"top\" bgcolor=\"#fff\" colspan=\"2\">x</td></tr></table>")]
    [TestCase("<font color=\"red\" face=\"Arial\" size=\"2\">x</font>", "<font color=\"red\" face=\"Arial\" size=\"2\">x</font>")]
    [TestCase("Tom &amp; Jerry &lt;3", "Tom &amp; Jerry &lt;3")]
    [TestCase("<p>unclosed <b>bold", "<p>unclosed <b>bold")]
    public void SanitizeInbound_StructureAndTextFormatting_IsKept(string html, string expected)
    {
        Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo(expected));
    }

    [TestCase("", "")]
    [TestCase(null, "")]
    public void SanitizeInbound_Empty_ReturnsEmpty(string? html, string expected)
    {
        Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo(expected));
    }

    [Test]
    public void SanitizeInbound_DocumentWrapper_IsDroppedAndTheBodyKept()
    {
        const string html =
            "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><title>Tajný předmět</title>" +
            "<style>p{color:red}</style></head><body class=\"x\"><p>ok</p></body></html>";

        Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo("<p>ok</p>"));
    }

    // ---- links ----------------------------------------------------------------------------------------------------------------------------

    [TestCase("<a href=\"https://example.com/?a=1&amp;b=2\">x</a>", "<a href=\"https://example.com/?a=1&amp;b=2\" target=\"_blank\" rel=\"noopener noreferrer\">x</a>")]
    [TestCase("<a href=\"HTTP://example.com\">x</a>", "<a href=\"HTTP://example.com\" target=\"_blank\" rel=\"noopener noreferrer\">x</a>")]
    [TestCase("<a href=\"mailto:info@tabory.cz\">x</a>", "<a href=\"mailto:info@tabory.cz\" target=\"_blank\" rel=\"noopener noreferrer\">x</a>")]
    [TestCase("<a href=\"tel:+420123456789\">x</a>", "<a href=\"tel:+420123456789\" target=\"_blank\" rel=\"noopener noreferrer\">x</a>")]
    public void SanitizeInbound_SafeLink_IsKeptWithOurTargetAndRel(string html, string expected)
    {
        Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo(expected));
    }

    [Test]
    public void SanitizeInbound_TargetAndRelOfTheSender_AreReplaced()
    {
        // _top and an opener of the sender would let the link leave the sandbox of the frame or keep a handle on the mailbox.
        Assert.That(EmailHtml.SanitizeInbound("<a href=\"https://e.cz\" target=\"_top\" rel=\"opener\" class=\"btn\" id=\"x\" name=\"y\">x</a>"),
            Is.EqualTo("<a href=\"https://e.cz\" target=\"_blank\" rel=\"noopener noreferrer\">x</a>"));
    }

    [TestCase("<a href=\"javascript:alert(1)\">x</a>")]
    [TestCase("<a href=javascript:alert(1)>x</a>")]
    [TestCase("<a href=\"JaVaScRiPt:alert(1)\">x</a>")]
    [TestCase("<a href=\" javascript:alert(1)\">x</a>")]
    [TestCase("<a href=\"java\tscript:alert(1)\">x</a>")]
    [TestCase("<a href=\"java\nscript:alert(1)\">x</a>")]
    [TestCase("<a href=\"&#106;avascript:alert(1)\">x</a>")]
    [TestCase("<a href=\"&#x6A;avascript&#58;alert(1)\">x</a>")]
    [TestCase("<a href=\"javascript&colon;alert(1)\">x</a>")]
    [TestCase("<a href=\"vbscript:msgbox(1)\">x</a>")]
    [TestCase("<a href=\"data:text/html,<script>alert(1)</script>\">x</a>")]
    [TestCase("<a href=\"file:///etc/passwd\">x</a>")]
    [TestCase("<a href=\"blob:https://evil.example/1\">x</a>")]
    [TestCase("<a href=\"ftp://evil.example/x\">x</a>")]
    [TestCase("<a href=\"cid:logo123\">x</a>")]
    [TestCase("<a href=\"//evil.example/x\">x</a>")]
    [TestCase("<a href=\"/parent/applications?id=1:2\">x</a>")]
    [TestCase("<a href=\"#anchor\">x</a>")]
    [TestCase("<a href=\"x.html\">x</a>")]
    public void SanitizeInbound_LinkWithoutAnExplicitSafeScheme_LosesTheHref(string html)
    {
        // A relative address or "//host" would resolve against our own origin, so only an explicit http, https, mailto or tel address stays.
        Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo("<a>x</a>"));
    }

    [TestCase("<a href=\"https://example.com\" href=\"javascript:alert(1)\">x</a>", "<a href=\"https://example.com\" target=\"_blank\" rel=\"noopener noreferrer\">x</a>")]
    [TestCase("<a href=\"javascript:alert(1)\" href=\"https://example.com\">x</a>", "<a>x</a>")]
    [TestCase("<p href=\"https://example.com\">x</p>", "<p>x</p>")]
    public void SanitizeInbound_RepeatedOrMisplacedHref_IsReadAsABrowserReadsIt(string html, string expected)
    {
        Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo(expected));
    }

    // ---- what loads, embeds or submits ---------------------------------------------------------------------------------------------------

    [TestCase("a<img src=\"https://tracker.example/p.gif\" width=\"1\" height=\"1\">b", "ab")]
    [TestCase("a<img src=\"cid:logo123\" alt=\"Logo\">b", "ab")]
    [TestCase("a<img src=\"data:image/png;base64,AAAA\">b", "ab")]
    [TestCase("a<img src=x onerror=alert(1)>b", "ab")]
    [TestCase("a<IMG SRC=javascript:alert(1)>b", "ab")]
    [TestCase("a<picture><source srcset=\"https://t.example/p.gif\"><img src=x></picture>b", "ab")]
    [TestCase("a<video src=\"https://t.example/v.mp4\" autoplay>záloha</video>b", "azálohab")]
    [TestCase("a<audio src=\"https://t.example/a.mp3\"></audio>b", "ab")]
    [TestCase("a<input type=\"image\" src=\"https://t.example/p.gif\">b", "ab")]
    public void SanitizeInbound_Images_AreGone(string html, string expected)
    {
        // Remote images are the tracking pixel of a stranger; cid: and data: images are not shown either.
        Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo(expected));
    }

    [TestCase("<script>alert(1)</script>ok")]
    [TestCase("<SCRIPT type=\"text/javascript\">alert('</p>')</SCRIPT >ok")]
    [TestCase("<style>body{background:url(javascript:alert(1))}</style>ok")]
    [TestCase("<iframe src=\"https://evil.example\">vnitřek</iframe>ok")]
    [TestCase("<iframe srcdoc=\"&lt;script&gt;alert(1)&lt;/script&gt;\"></iframe>ok")]
    [TestCase("<svg onload=alert(1)><script>alert(1)</script></svg>ok")]
    [TestCase("<math><mi>x</mi></math>ok")]
    [TestCase("<object data=\"x.swf\"><embed src=\"x.swf\"></object>ok")]
    [TestCase("<textarea><img src=x onerror=alert(1)></textarea>ok")]
    [TestCase("<noscript>vnitřek</noscript>ok")]
    [TestCase("<template><script>alert(1)</script></template>ok")]
    [TestCase("<title>Tajný předmět</title>ok")]
    [TestCase("<!-- <script>alert(1)</script> -->ok")]
    [TestCase("<!--[if mso]><p>Outlook</p><![endif]-->ok")]
    [TestCase("<!-->ok")]
    [TestCase("<?xml version=\"1.0\"?>ok")]
    [TestCase("<!ENTITY x \"y\">ok")]
    [TestCase("<!DOCTYPE html PUBLIC \"-//W3C//DTD XHTML 1.0 Transitional//EN\">ok")]
    public void SanitizeInbound_ScriptsStylesFramesAndComments_AreGoneWithTheirContent(string html)
    {
        Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo("ok"));
    }

    [TestCase("<form action=\"https://evil.example\"><input name=\"heslo\"><button formaction=\"javascript:alert(1)\">Odeslat</button></form>", "Odeslat")]
    [TestCase("<base href=\"https://evil.example/\"><link rel=\"stylesheet\" href=\"https://evil.example/x.css\">ok", "ok")]
    [TestCase("<meta http-equiv=\"refresh\" content=\"0;url=https://evil.example\">ok", "ok")]
    [TestCase("<o:p>Word</o:p>", "Word")]
    [TestCase("<custom-element onclick=alert(1)>text</custom-element>", "text")]
    [TestCase("<details open ontoggle=alert(1)>text</details>", "text")]
    [TestCase("<scr<script>ipt>alert(1)</script>", "ipt>alert(1)")]
    public void SanitizeInbound_OtherTags_AreRemovedButTheirTextKept(string html, string expected)
    {
        Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo(expected));
    }

    [Test]
    public void SanitizeInbound_RawTextElementEndingInsideAnAttribute_EndsWhereTheBrowserEndsIt()
    {
        // mXSS: a browser ends <noscript> at the first "</noscript>", even inside a quoted attribute; the <img> after it becomes a real
        // element. The sanitizer reads it the same way, and the image is not allowed anyway.
        Assert.That(EmailHtml.SanitizeInbound("<noscript><p title=\"</noscript><img src=x onerror=alert(1)>\"></noscript>ok"),
            Is.EqualTo("\">ok"));
    }

    [TestCase("a < b > c", "a &lt; b > c")]
    [TestCase("<3 tábory", "&lt;3 tábory")]
    [TestCase("<<script>alert(1)</script>p>", "&lt;p>")]
    [TestCase("<a href=\"https://example.com\" title=\"unterminated>text", "&lt;a href=\"https://example.com\" title=\"unterminated>text")]
    public void SanitizeInbound_TextThatIsNotMarkup_StaysText(string html, string expected)
    {
        Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo(expected));
    }

    // ---- attributes and styles -------------------------------------------------------------------------------------------------------

    [TestCase("<p onclick=\"alert(1)\">x</p>", "<p>x</p>")]
    [TestCase("<p ONMOUSEOVER=alert(1) align=center>x</p>", "<p align=\"center\">x</p>")]
    [TestCase("<a/href=\"javascript:alert(1)\"/onclick=alert(2)>x</a>", "<a>x</a>")]
    [TestCase("<p class=\"a\" id=\"b\" name=\"c\" role=\"d\" data-x=\"1\" formaction=\"https://evil.example\" srcdoc=\"x\">x</p>", "<p>x</p>")]
    [TestCase("<p title='x\" onmouseover=\"alert(1)'>x</p>", "<p title=\"x&quot; onmouseover=&quot;alert(1)\">x</p>")]
    public void SanitizeInbound_AttributesOutsideTheAllowList_AreRemoved(string html, string expected)
    {
        Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo(expected));
    }

    [TestCase("<div style=\"color:#1e3a5f;padding:12px 24px\">x</div>", "<div style=\"color:#1e3a5f;padding:12px 24px\">x</div>")]
    [TestCase("<p style=color:red>x</p>", "<p style=\"color:red\">x</p>")]
    [TestCase("<p style=\"background-color:rgb(255, 0, 0);color:rgba(0,0,0,.5)\">x</p>", "<p style=\"background-color:rgb(255, 0, 0);color:rgba(0,0,0,.5)\">x</p>")]
    [TestCase("<p style=\"font-family:Arial,sans-serif;FONT-SIZE:11pt\">x</p>", "<p style=\"font-family:Arial,sans-serif;font-size:11pt\">x</p>")]
    // A declaration of a property outside the list goes alone; the rest of the style stays.
    [TestCase("<span style=\"mso-fareast-font-family:Calibri;font-size:11pt\">x</span>", "<span style=\"font-size:11pt\">x</span>")]
    // No positioning: a mail must not cover the interface around its frame.
    [TestCase("<div style=\"position:fixed;top:0;left:0;z-index:9999;width:100%;height:100%\">x</div>", "<div style=\"width:100%;height:100%\">x</div>")]
    public void SanitizeInbound_Style_KeepsOnlyKnownPropertiesWithSafeValues(string html, string expected)
    {
        Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo(expected));
    }

    [TestCase("<div style=\"background:url(https://tracker.example/p.gif)\">x</div>")]
    [TestCase("<div style=\"background:URL(javascript:alert(1))\">x</div>")]
    [TestCase("<div style=\"width:expression(alert(1))\">x</div>")]
    [TestCase("<div style=\"width:calc(100% - 10px)\">x</div>")]
    [TestCase("<div style=\"color:var(--secret)\">x</div>")]
    [TestCase("<div style=\"width:attr(data-x)\">x</div>")]
    [TestCase("<div style=\"behavior:url(x.htc)\">x</div>")]
    [TestCase("<div style=\"-moz-binding:url(x.xml#xss)\">x</div>")]
    [TestCase("<div style=\"color:\\72ed\">x</div>")]
    [TestCase("<div style=\"width:expr/**/ession(alert(1))\">x</div>")]
    [TestCase("<div style=\"@import 'https://evil.example/x.css'\">x</div>")]
    [TestCase("<div style=\"color:red</style><script>alert(1)</script>\">x</div>")]
    public void SanitizeInbound_DangerousStyleValue_IsRemoved(string html)
    {
        Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo("<div>x</div>"));
    }

    [Test]
    public void SanitizeInbound_DangerousDeclaration_IsRemovedAloneAndTheRestStays()
    {
        Assert.That(
            EmailHtml.SanitizeInbound("<div style=\"background-color:red;background:url(//t.example/p.gif);color:inherit;x:y\">x</div>"),
            Is.EqualTo("<div style=\"background-color:red;color:inherit\">x</div>"));
    }

    [Test]
    public void SanitizeInbound_VeryLongStyleValue_IsRemoved()
    {
        Assert.That(EmailHtml.SanitizeInbound($"<div style=\"width:{new string('9', 200)}px\">x</div>"), Is.EqualTo("<div>x</div>"));
    }

    // ---- polyglots ------------------------------------------------------------------------------------------------------------------------

    private static readonly string[] Payloads =
    [
        "<img src=x onerror=alert(1)>",
        "<svg/onload=alert(1)>",
        "<body onload=alert(1)>",
        "<iframe srcdoc=\"<script>alert(1)</script>\"></iframe>",
        "<a href=\"jav&#x09;ascript:alert(1)\">x</a>",
        "<math><mtext><table><mglyph><style><img src=x onerror=alert(1)>",
        "<div style=\"background:url(javascript:alert(1))\">x</div>",
        "<input onfocus=alert(1) autofocus>",
        "<link rel=stylesheet href=//evil.example/x.css>",
        "<form><button formaction=javascript:alert(1)>x</button></form>",
        "<a href=\"https://e.cz\"><img src=x onerror=alert(1)></a>",
        "<object data=\"javascript:alert(1)\"></object>",
        "<meta http-equiv=refresh content=\"0;url=javascript:alert(1)\">",
        "<table background=\"javascript:alert(1)\"><td background=\"https://t.example/p.gif\">x</td></table>",
        "<p style=\"background-image:url('https://t.example/p.gif')\">x</p>",
        "<xmp><img src=x onerror=alert(1)></xmp>",
        "<b <script>alert(1)</script>>x</b>",
        "<a href=\"https://e.cz\" onclick=\"alert(1)\" style=\"x:expression(alert(1))\">x</a>"
    ];

    [TestCaseSource(nameof(Payloads))]
    public void SanitizeInbound_KnownPayloads_LeaveNothingExecutableOrLoading(string payload)
    {
        var output = EmailHtml.SanitizeInbound(payload);

        var dangerous = Regex.IsMatch(
            output,
            @"<\s*(script|img|iframe|svg|object|embed|form|input|button|base|meta|link|style|video|audio|source|picture|math)\b|\son\w+\s*=|javascript:|url\s*\(|expression|background=",
            RegexOptions.IgnoreCase);

        Assert.That(dangerous, Is.False, output);
    }

    [Test]
    public void SanitizeInbound_IsIdempotent()
    {
        const string html = "<P CLASS=x onclick=y>Tom &amp; Jerry <a href='https://e.cz/?a=1&b=2' target=_top>odkaz</a><script>x</script><img src=x> a < b" +
                            "<span style=\"color:red;position:fixed\">s</span></P>";

        var once = EmailHtml.SanitizeInbound(html);

        Assert.That(once, Is.EqualTo(
            "<p>Tom &amp; Jerry <a href=\"https://e.cz/?a=1&amp;b=2\" target=\"_blank\" rel=\"noopener noreferrer\">odkaz</a> a &lt; b<span style=\"color:red\">s</span></p>"));
        Assert.That(EmailHtml.SanitizeInbound(once), Is.EqualTo(once));
    }
}
