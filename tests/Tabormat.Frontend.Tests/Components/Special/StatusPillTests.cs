using Bunit;
using Tabormat.Frontend.Components.Data;
using Tabormat.Frontend.Components.Special;
using Tabormat.Shared.Enums;
using static Tabormat.Frontend.Components.Data.Badge;

namespace Tabormat.Frontend.Tests.Components.Special;

/// <summary>
/// StatusPill maps a status to a Czech label and a <see cref="Badge"/> variant; how a variant looks is BadgeTests' job,
/// so the variant is read from the rendered Badge.
/// </summary>
[TestFixture]
public class StatusPillTests : BunitContext
{
    private const string Unknown = "Neznámý";

    private (string Text, BadgeVariant Variant, bool Dot) Rendered(Action<ComponentParameterCollectionBuilder<StatusPill>> parameters)
    {
        var badge = Render(parameters).FindComponent<Badge>();
        return (badge.Find("span").TextContent.Trim(), badge.Instance.Variant, badge.Instance.DotIndicator);
    }

    [TestCase(ApplicationStatus.New, "Nová", BadgeVariant.Info)]
    [TestCase(ApplicationStatus.PendingCompletion, "Čeká na doplnění", BadgeVariant.Warning)]
    [TestCase(ApplicationStatus.Approved, "Schváleno", BadgeVariant.Success)]
    [TestCase(ApplicationStatus.Rejected, "Zamítnuto", BadgeVariant.Error)]
    [TestCase(ApplicationStatus.Cancelled, "Zrušeno", BadgeVariant.Neutral)]
    public void ApplicationStatus_LabelAndVariant(ApplicationStatus status, string text, BadgeVariant variant)
    {
        Assert.That(Rendered(p => p.Add(x => x.ApplicationStatus, status)), Is.EqualTo((text, variant, false)));
    }

    // D-128: a substitute says its place in the line, and has a colour of its own (not the grey of „Zrušeno“).
    [TestCase(1, "Náhradník — pořadí 1")]
    [TestCase(12, "Náhradník — pořadí 12")]
    [TestCase(null, "Náhradník")]
    public void ApplicationStatus_Waitlisted_SaysThePlaceInTheLine(int? position, string text)
    {
        Assert.That(Rendered(p => p.Add(x => x.ApplicationStatus, ApplicationStatus.Waitlisted).Add(x => x.WaitlistPosition, position)),
            Is.EqualTo((text, BadgeVariant.Partial, false)));
    }

    // The position belongs to a substitute only.
    [Test]
    public void ApplicationStatus_AnotherStatus_IgnoresTheWaitlistPosition()
    {
        Assert.That(Rendered(p => p.Add(x => x.ApplicationStatus, ApplicationStatus.New).Add(x => x.WaitlistPosition, 3)),
            Is.EqualTo(("Nová", BadgeVariant.Info, false)));
    }

    // A never-submitted application (SubmittedAt null) is not „Nová“: the organizer does not see it.
    [TestCase(ApplicationStatus.New, StatusPill.DraftLabel, BadgeVariant.Neutral)]
    [TestCase(ApplicationStatus.Cancelled, "Zrušeno", BadgeVariant.Neutral)]
    public void ApplicationStatus_Draft_IsNeodeslanaUntilCancelled(ApplicationStatus status, string text, BadgeVariant variant)
    {
        Assert.That(Rendered(p => p.Add(x => x.ApplicationStatus, status).Add(x => x.IsDraft, true)), Is.EqualTo((text, variant, false)));
    }

    [TestCase(InvoiceStatus.Draft, null, "Koncept", BadgeVariant.Neutral)]
    [TestCase(InvoiceStatus.Issued, null, "Vystaveno", BadgeVariant.Info)]
    [TestCase(InvoiceStatus.Issued, true, "Vystaveno", BadgeVariant.Info)]
    [TestCase(InvoiceStatus.Issued, false, "Vystaveno", BadgeVariant.Info)]
    [TestCase(InvoiceStatus.Sent, null, "Odesláno", BadgeVariant.Warning)]
    [TestCase(InvoiceStatus.Sent, true, "Odesláno", BadgeVariant.Warning)]
    // B-196: partially paid had the blue of "Vystaveno"; two different states looked the same in the unpaid list.
    [TestCase(InvoiceStatus.PartiallyPaid, null, "Částečně uhrazeno", BadgeVariant.Partial)]
    [TestCase(InvoiceStatus.Paid, null, "Uhrazeno", BadgeVariant.Success)]
    [TestCase(InvoiceStatus.Overdue, null, "Po splatnosti", BadgeVariant.Error)]
    [TestCase(InvoiceStatus.Cancelled, null, "Stornováno", BadgeVariant.Neutral)]
    public void InvoiceStatus_LabelAndVariant_TheOriginDoesNotChangeTheStatusWord(InvoiceStatus status, bool? isGenerated, string text, BadgeVariant variant)
    {
        Assert.That(Rendered(p => p.Add(x => x.InvoiceStatus, status).Add(x => x.IsGenerated, isGenerated)), Is.EqualTo((text, variant, false)));
    }

    // The status of an issued invoice is „Vystaveno“ everywhere (the status filter says so); whether the app generated the
    // invoice or the organizer uploaded it is a secondary note next to the badge, only while the invoice is issued.
    [TestCase(InvoiceStatus.Issued, true, "Vygenerovaná")]
    [TestCase(InvoiceStatus.Issued, false, "Nahraná")]
    [TestCase(InvoiceStatus.Issued, null, null)]
    [TestCase(InvoiceStatus.Sent, true, null)]
    [TestCase(InvoiceStatus.Paid, false, null)]
    public void InvoiceOrigin_IsASecondaryNote_OnlyForAnIssuedInvoiceWithKnownOrigin(InvoiceStatus status, bool? isGenerated, string? expectedOrigin)
    {
        var cut = Render<StatusPill>(p => p.Add(x => x.InvoiceStatus, status).Add(x => x.IsGenerated, isGenerated));

        Assert.That(cut.FindAll("[data-invoice-origin]").SingleOrDefault()?.TextContent.Trim(), Is.EqualTo(expectedOrigin));
    }

    [TestCase(ApplicationDocumentStatus.PendingReview, "Čeká na kontrolu", BadgeVariant.Warning)]
    [TestCase(ApplicationDocumentStatus.Approved, "Schváleno", BadgeVariant.Success)]
    [TestCase(ApplicationDocumentStatus.Rejected, "Zamítnuto", BadgeVariant.Error)]
    public void DocumentStatus_LabelAndVariant(ApplicationDocumentStatus status, string text, BadgeVariant variant)
    {
        Assert.That(Rendered(p => p.Add(x => x.DocumentStatus, status)), Is.EqualTo((text, variant, false)));
    }

    [TestCase(PaymentStatus.Unpaid, "Neuhrazeno", BadgeVariant.Warning)]
    [TestCase(PaymentStatus.Paid, "Uhrazeno", BadgeVariant.Success)]
    [TestCase(PaymentStatus.Refunded, "Vráceno", BadgeVariant.Neutral)]
    public void PaymentStatus_LabelAndVariant(PaymentStatus status, string text, BadgeVariant variant)
    {
        Assert.That(Rendered(p => p.Add(x => x.PaymentStatus, status)), Is.EqualTo((text, variant, false)));
    }

    // ===== Every enum value has a label: a new value must not fall back to „Neznámý“ =====

    [Test]
    public void NoStatus_RendersTheUnknownFallback()
    {
        Assert.That(Rendered(_ => { }), Is.EqualTo((Unknown, BadgeVariant.Neutral, false)));
    }

    private static IEnumerable<TestCaseData> EveryStatusValue()
    {
        foreach (var v in Enum.GetValues<ApplicationStatus>()) yield return Value(nameof(ApplicationStatus), v, p => p.Add(x => x.ApplicationStatus, v));
        foreach (var v in Enum.GetValues<InvoiceStatus>()) yield return Value(nameof(InvoiceStatus), v, p => p.Add(x => x.InvoiceStatus, v));
        foreach (var v in Enum.GetValues<ApplicationDocumentStatus>()) yield return Value(nameof(ApplicationDocumentStatus), v, p => p.Add(x => x.DocumentStatus, v));
        foreach (var v in Enum.GetValues<PaymentStatus>()) yield return Value(nameof(PaymentStatus), v, p => p.Add(x => x.PaymentStatus, v));
    }

    private static TestCaseData Value(string enumName, Enum value, Action<ComponentParameterCollectionBuilder<StatusPill>> parameters) =>
        new TestCaseData(parameters).SetArgDisplayNames($"{enumName}.{value}");

    [TestCaseSource(nameof(EveryStatusValue))]
    public void EveryStatusValue_HasItsOwnCzechLabel(Action<ComponentParameterCollectionBuilder<StatusPill>> parameters)
    {
        Assert.That(Rendered(parameters).Text, Is.Not.EqualTo(Unknown));
    }

    // ===== Priority and the dot =====

    [Test]
    public void SeveralStatuses_TheFirstInDeclarationOrderWins()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Rendered(p => p.Add(x => x.ApplicationStatus, ApplicationStatus.Approved).Add(x => x.InvoiceStatus, InvoiceStatus.Draft)).Text, Is.EqualTo("Schváleno"));
            Assert.That(Rendered(p => p.Add(x => x.InvoiceStatus, InvoiceStatus.Paid).Add(x => x.DocumentStatus, ApplicationDocumentStatus.Rejected)).Text, Is.EqualTo("Uhrazeno"));
            Assert.That(Rendered(p => p.Add(x => x.DocumentStatus, ApplicationDocumentStatus.Approved).Add(x => x.PaymentStatus, PaymentStatus.Unpaid)).Text, Is.EqualTo("Schváleno"));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DotIndicator_IsPassedToTheBadge(bool dot)
    {
        Assert.That(Rendered(p => p.Add(x => x.ApplicationStatus, ApplicationStatus.Approved).Add(x => x.DotIndicator, dot)).Dot, Is.EqualTo(dot));
    }
}
