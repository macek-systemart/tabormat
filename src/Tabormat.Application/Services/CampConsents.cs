using System.Security.Cryptography;
using System.Text.Json;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using static Tabormat.Shared.Enums.ApplicationFieldMode;

namespace Tabormat.Application.Services;

/// <summary>One effective set for the editor, registration, wizard, submission and checklist.</summary>
internal static class CampConsents
{
    public static CampConsentSettings Resolve(Camp? camp, CampConsentSettings? patch = null) => new()
    {
        DataProcessing = patch?.DataProcessing ?? camp?.ConsentSettings?.DataProcessing ?? Required,
        PrivacyPolicy = patch?.PrivacyPolicy ?? camp?.ConsentSettings?.PrivacyPolicy ?? Required,
        Terms = patch?.Terms ?? camp?.ConsentSettings?.Terms ?? (camp?.TermsEnabled == true && !string.IsNullOrWhiteSpace(camp.TermsText) ? Required : Hidden),
        Custom = patch?.Custom ?? camp?.ConsentSettings?.Custom ?? [],
    };

    public static async Task<string?> ApplyAsync(Camp camp, CampConsentSettings patch, ICampRepository camps, CancellationToken cancellationToken)
    {
        var settings = Resolve(camp, patch);
        var custom = settings.Custom!;
        if (!Enum.IsDefined(settings.DataProcessing!.Value) || !Enum.IsDefined(settings.PrivacyPolicy!.Value) || !Enum.IsDefined(settings.Terms!.Value)
            || custom.Any(c => c is null || !Enum.IsDefined(c.Mode)))
            return "Neplatný režim souhlasu.";
        if (custom.Count > 30)
            return "U jedné akce můžete nastavit nejvýše 30 vlastních souhlasů.";
        if (custom.Count != 0 && !await camps.OwnsDistinctConsentRevisionsAsync(camp.OrganizerId, custom.Select(c => c.RevisionId).ToArray(), cancellationToken))
            return "Vyberte každý vlastní souhlas jen jednou a z knihovny své organizace.";

        camp.ConsentSettings = settings;
        camp.TermsEnabled = settings.Terms != Hidden;
        return null;
    }

    public static bool HasWording(Camp? camp, OrganizerConsentTexts? texts)
    {
        var settings = Resolve(camp);
        return (settings.DataProcessing == Hidden || !string.IsNullOrWhiteSpace(texts?.DataProcessingText))
            && (settings.PrivacyPolicy == Hidden || !string.IsNullOrWhiteSpace(texts?.PrivacyPolicyConsentText))
            && (settings.Terms == Hidden || !string.IsNullOrWhiteSpace(camp?.TermsText));
    }

    public static async Task<List<ConsentDefinition>?> DefinitionsAsync(Camp camp, OrganizerPrivacyPolicy? policy,
        OrganizerConsentTexts? texts, IOrganizerConsentTextsRepository repository, CancellationToken cancellationToken)
    {
        if (policy is null || !HasWording(camp, texts))
            return null;
        var settings = Resolve(camp);
        var definitions = new List<ConsentDefinition>();
        if (settings.DataProcessing != Hidden)
            definitions.Add(new(ConsentKeys.DataProcessing, settings.DataProcessing!.Value, "Zpracování osobních údajů",
                texts!.DataProcessingText, texts.DataProcessingText, texts.DataProcessingVersion));
        if (settings.Terms != Hidden)
            definitions.Add(new(ConsentKeys.Terms, settings.Terms!.Value, "Podmínky účasti", "Souhlasím s podmínkami účasti.", camp.TermsText!, camp.TermsVersion));
        if (settings.PrivacyPolicy != Hidden)
            definitions.Add(new(ConsentKeys.PrivacyPolicy, settings.PrivacyPolicy!.Value, "Zásady ochrany osobních údajů pořadatele",
                texts!.PrivacyPolicyConsentText, policy.Content, texts.PrivacyPolicyConsentVersion, policy.Version));

        var selected = settings.Custom!.Where(c => c.Mode != Hidden).ToList();
        if (selected.Count == 0)
            return definitions;
        var revisions = (await repository.GetRevisionsAsync(camp.OrganizerId, selected.Select(c => c.RevisionId).ToArray(), cancellationToken)).ToDictionary(r => r.Id);
        foreach (var item in selected)
        {
            if (!revisions.TryGetValue(item.RevisionId, out var r))
                return null;
            definitions.Add(new(r.Id.ToString(), item.Mode, r.Name, r.Description, r.Text, r.Version));
        }
        return definitions;
    }

    public static string Fingerprint(Guid campId, IEnumerable<ConsentDefinition> definitions) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { campId, definitions })));

    public static string? RequestError(UpsertConsentsRequest request, Guid campId, List<ConsentDefinition> definitions)
    {
        var processing = definitions.Find(d => d.Key == ConsentKeys.DataProcessing);
        var privacy = definitions.Find(d => d.Key == ConsentKeys.PrivacyPolicy);
        if (request.OrganizerPrivacyPolicyConsent && request.OrganizerPrivacyPolicyVersion != privacy?.PolicyVersion)
            return ConsentsService.OrganizerPolicyChangedError;
        if (request.ConsentFingerprint != Fingerprint(campId, definitions)
            || (request.DataProcessingConsent && request.DataProcessingVersion != processing?.Version)
            || (request.OrganizerPrivacyPolicyConsent && request.PrivacyPolicyConsentTextVersion != privacy?.Version)
            || (request.CampTermsConsent && !definitions.Exists(d => d.Key == ConsentKeys.Terms)))
            return ConsentsService.ConsentTextsChangedError;

        var customKeys = definitions.Where(d => Guid.TryParse(d.Key, out _)).Select(d => d.Key).ToHashSet();
        return request.CustomAnswers is not null && customKeys.SetEquals(request.CustomAnswers.Keys) ? null : ConsentsService.ConsentTextsChangedError;
    }

    public const string RequiredError = "Pro odeslání přihlášky musíte udělit všechny požadované souhlasy.";

    public static string? SubmissionError(Camp camp, ApplicationConsents? given, List<ConsentDefinition> definitions,
        OrganizerPrivacyPolicy policy, OrganizerConsentTexts? texts)
    {
        if (given?.Evidence is { } evidence)
        {
            if (!definitions.SequenceEqual(evidence.Answers.Select(a => a.Definition)))
            {
                var previous = evidence.Answers.Find(a => a.Definition.Key == ConsentKeys.PrivacyPolicy);
                return previous is not null && previous.Definition.PolicyVersion != policy.Version
                    ? ConsentsService.OrganizerPolicyChangedError : ConsentsService.ConsentTextsChangedError;
            }
            return Satisfied(evidence.Answers) ? null : RequiredError;
        }

        if (definitions.Count == 0)
            return null;
        // Pre-upgrade drafts can only prove the original built-ins; never upgrade them to a new document or mode.
        if (given is null || camp.ConsentSettings is not null || !given.DataProcessingConsent || !given.OrganizerPrivacyPolicyConsent)
            return RequiredError;
        if (definitions.Exists(d => d.Key == ConsentKeys.Terms))
        {
            if (!given.CampTermsConsent) return RequiredError;
            if (given.CampTermsSnapshot != camp.TermsText) return ConsentsService.ConsentTextsChangedError;
        }
        return ConsentsService.CurrentWordingError(given, policy, texts);
    }

    public static bool Satisfied(IEnumerable<ConsentAnswer> answers) => answers.All(a => a.Definition.Mode != Required || a.Accepted);
}
