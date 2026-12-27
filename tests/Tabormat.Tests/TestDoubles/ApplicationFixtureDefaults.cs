using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// Společný výchozí stav fixture služeb přihlášek (<see cref="ApplicationLifecycleFixture"/>,
/// <see cref="ParticipantQueryFixture"/>, <see cref="ParticipantExportFixture"/>, <see cref="BulkEmailFixture"/>):
/// pevné hodiny, udělené souhlasy a dávková načtení odvozená z jednotlivých.
/// <para>
/// Dávkové načtení (GetByApplicationIdsAsync) vrací sjednocení jednotlivých záznamů, které si test nastaví přes
/// GetByApplicationIdAsync — stejně jako skutečný repozitář vrací pro seznam ID právě záznamy těchto ID. Že služba
/// nečte po jednom (N+1), hlídají testy dávkového načtení a integrační ListPagingAndBatchLoadingTests.
/// </para>
/// </summary>
public static class ApplicationFixtureDefaults
{
    /// <summary>Hodiny služeb: pevný okamžik, aby testy časových razítek porovnávaly přesnou hodnotu.</summary>
    public static readonly DateTime Now = new(2026, 5, 4, 9, 30, 0, DateTimeKind.Utc);

    /// <summary>Všechny povinné souhlasy udělené (zásady pořadatele a jeho texty souhlasů ve verzi 1).</summary>
    public static ApplicationConsents AllConsentsGiven(Guid applicationId) => new()
    {
        Id = Guid.NewGuid(),
        ApplicationId = applicationId,
        DataProcessingConsent = true,
        DataProcessingConsentAt = Now,
        DataProcessingConsentVersion = 1,
        DataProcessingConsentText = CompleteConsentTexts(Guid.Empty).DataProcessingText,
        CampTermsConsent = true,
        CampTermsConsentAt = Now,
        OrganizerPrivacyPolicyConsent = true,
        OrganizerPrivacyPolicyConsentAt = Now,
        OrganizerPrivacyPolicyVersion = 1,
        OrganizerPrivacyPolicyConsentTextVersion = 1,
        OrganizerPrivacyPolicyConsentText = CompleteConsentTexts(Guid.Empty).PrivacyPolicyConsentText,
        CreatedAt = Now
    };

    /// <summary>Texty souhlasů pořadatele, všechny vyplněné ve verzi 1 (zjevně smyšlené).</summary>
    public static OrganizerConsentTexts CompleteConsentTexts(Guid organizerId) => new()
    {
        Id = Guid.NewGuid(),
        OrganizerId = organizerId,
        DataProcessingText = "Ukázkový text souhlasu se zpracováním – není právní vzor.",
        DataProcessingVersion = 1,
        PrivacyPolicyConsentText = "Ukázkový text potvrzení zásad – není právní vzor.",
        PrivacyPolicyConsentVersion = 1,
        SelfDepartureText = "Ukázkový text samostatného odjezdu – není právní vzor.",
        SelfDepartureVersion = 1,
    };

    /// <summary>Každý pořadatel má vyplněné texty souhlasů.</summary>
    public static void FillConsentTexts(Mock<IOrganizerConsentTextsRepository> texts) =>
        texts.Setup(x => x.GetByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid organizerId, CancellationToken _) => CompleteConsentTexts(organizerId));

    /// <summary>Rodič udělil všechny souhlasy (výchozí stav každé přihlášky).</summary>
    public static void GiveAllConsents(Mock<IApplicationConsentsRepository> consents) =>
        consents.Setup(x => x.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid appId, CancellationToken _) => AllConsentsGiven(appId));

    /// <summary>E-mail se zařadí do fronty.</summary>
    public static void QueueEveryEmail(Mock<IEmailQueueService> emailQueue) =>
        emailQueue.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

    /// <summary>Šablona e-mailu chybí: služba použije záložní předmět a text.</summary>
    public static void RenderNoTemplate(Mock<IEmailTemplateRenderer> renderer) =>
        renderer.Setup(x => x.RenderAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((null as Tabormat.Shared.DTOs.RenderedEmailResponse, "Template not found", 404));

    /// <summary>Událost bez možností dopravy a přihlášky bez zvolené dopravy (D-145): seznam a export nemají co ukázat.</summary>
    public static void NoTransport(Mock<ILogisticsRepository> logistics)
    {
        logistics.Setup(x => x.GetOptionsByCampIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        logistics.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
    }

    /// <summary>Přihlášky nemají faktury.</summary>
    public static void NoInvoices(Mock<IInvoiceRepository> invoices) =>
        invoices.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

    public static void BatchChildInfosFromSingle(Mock<IChildInfoRepository> childInfos) =>
        childInfos.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .Returns((List<Guid> ids, CancellationToken ct) => UnionAsync(ids, id => childInfos.Object.GetByApplicationIdAsync(id, ct)));

    public static void BatchPrimaryGuardiansFromSingle(Mock<IPrimaryGuardianRepository> guardians) =>
        guardians.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .Returns((List<Guid> ids, CancellationToken ct) => UnionAsync(ids, id => guardians.Object.GetByApplicationIdAsync(id, ct)));

    public static void BatchSecondaryGuardiansFromSingle(Mock<ISecondaryGuardianRepository> guardians) =>
        guardians.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .Returns((List<Guid> ids, CancellationToken ct) => UnionAsync(ids, id => guardians.Object.GetByApplicationIdAsync(id, ct)));

    private static async Task<List<T>> UnionAsync<T>(List<Guid> ids, Func<Guid, Task<T?>> single) where T : class
    {
        var result = new List<T>();
        foreach (var id in ids)
        {
            if (await single(id) is { } item)
            {
                result.Add(item);
            }
        }
        return result;
    }
}
