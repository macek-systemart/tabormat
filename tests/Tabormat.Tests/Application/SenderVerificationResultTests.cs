using System.Text.Encodings.Web;
using System.Text.Json;
using Tabormat.Application.Models;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Application;

/// <summary>The result is stored as JSON next to the incoming message (D-094) and read back by the UI: its shape is a contract.</summary>
[TestFixture]
public class SenderVerificationResultTests
{
    private static readonly SenderVerificationResult Verified = new(
        SenderVerificationStatus.Verified,
        "Odesílatel ověřen: zpráva prošla kontrolou DMARC domény gmail.com (podpis DKIM i SPF).",
        SenderVerificationCause.None,
        new SpfCheck(SpfOutcome.Pass, "gmail.com"),
        [new DkimCheck("gmail.com", "20230601", DkimOutcome.Pass), new DkimCheck("mail-ej1-f41.google.com", null, DkimOutcome.PermError)],
        new DmarcCheck(DmarcOutcome.Pass, DmarcPolicyKind.Reject, "gmail.com", true, true));

    [Test]
    public void Json_UsesEnumNames_AndIsStable()
    {
        var json = JsonSerializer.Serialize(Verified, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        Assert.That(json, Is.EqualTo(
            "{\"Status\":\"Verified\"," +
            "\"Reason\":\"Odesílatel ověřen: zpráva prošla kontrolou DMARC domény gmail.com (podpis DKIM i SPF).\"," +
            "\"Cause\":\"None\"," +
            "\"Spf\":{\"Status\":\"Pass\",\"Domain\":\"gmail.com\"}," +
            "\"Dkim\":[{\"Domain\":\"gmail.com\",\"Selector\":\"20230601\",\"Status\":\"Pass\"}," +
            "{\"Domain\":\"mail-ej1-f41.google.com\",\"Selector\":null,\"Status\":\"PermError\"}]," +
            "\"Dmarc\":{\"Status\":\"Pass\",\"Policy\":\"Reject\",\"AuthorDomain\":\"gmail.com\",\"DkimAligned\":true,\"SpfAligned\":true}}"));
    }

    [Test]
    public void Json_RoundTrips()
    {
        var back = JsonSerializer.Deserialize<SenderVerificationResult>(JsonSerializer.Serialize(Verified));

        Assert.That(back, Is.EqualTo(Verified));
    }

    [Test]
    public void Json_RoundTrips_AnUnknownResultWithoutDetail()
    {
        var unknown = SenderVerificationResult.Unknown(SenderVerificationCause.Timeout, "Odesílatele se nepodařilo ověřit: ověření trvalo příliš dlouho.");

        var json = JsonSerializer.Serialize(unknown);

        Assert.Multiple(() =>
        {
            Assert.That(json, Does.Contain("\"Status\":\"Unknown\"").And.Contain("\"Cause\":\"Timeout\"").And.Contain("\"Dkim\":[]"));
            Assert.That(JsonSerializer.Deserialize<SenderVerificationResult>(json), Is.EqualTo(unknown));
        });
    }

    // Web defaults (camelCase, case-insensitive) read what the default options wrote: whichever the storing side uses.
    [Test]
    public void Json_ReadsWithWebOptions()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var back = JsonSerializer.Deserialize<SenderVerificationResult>(JsonSerializer.Serialize(Verified, web), web);

        Assert.That(back, Is.EqualTo(Verified));
    }

    // The result of ISenderVerifier and the column of InboundEmail share one enum (E2c): a second copy with the same names would
    // convert silently until someone reorders one of them.
    [Test]
    public void SenderVerificationStatus_IsDeclaredOnce_AndTheResultAndTheEntityUseThatOne()
    {
        var declarations = new[]
            {
                typeof(SenderVerificationResult).Assembly,
                typeof(SenderVerificationStatus).Assembly,
                typeof(Tabormat.Domain.Entities.InboundEmail).Assembly,
                typeof(Tabormat.Infrastructure.DependencyInjection).Assembly,
            }
            .Distinct()
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.Name == nameof(SenderVerificationStatus))
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(declarations, Is.EqualTo([typeof(SenderVerificationStatus)]));
            Assert.That(typeof(SenderVerificationResult).GetProperty(nameof(SenderVerificationResult.Status))!.PropertyType, Is.EqualTo(typeof(SenderVerificationStatus)));
            Assert.That(typeof(Tabormat.Domain.Entities.InboundEmail).GetProperty(nameof(Tabormat.Domain.Entities.InboundEmail.SenderVerification))!.PropertyType, Is.EqualTo(typeof(SenderVerificationStatus)));
        });
    }

    [Test]
    public void Equality_ComparesTheSignaturesByValue()
    {
        var same = Verified with { Dkim = [.. Verified.Dkim] };
        var other = Verified with { Dkim = [Verified.Dkim[0]] };

        Assert.Multiple(() =>
        {
            Assert.That(same, Is.EqualTo(Verified));
            Assert.That(same.GetHashCode(), Is.EqualTo(Verified.GetHashCode()));
            Assert.That(other, Is.Not.EqualTo(Verified));
        });
    }
}
