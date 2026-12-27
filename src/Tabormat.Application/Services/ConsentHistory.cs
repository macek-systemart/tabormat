using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <summary>Draft answers may change during completion. Submitted answers are never rebuilt from today's wording.</summary>
internal static class ConsentHistory
{
    public static bool NeedsPolicyRevision(ApplicationConsents row) =>
        row is { Evidence: null, OrganizerPrivacyPolicyConsent: true, OrganizerPrivacyPolicyVersion: > 0 };

    public static async Task<List<ConsentSubmission>> SubmissionsAsync(ApplicationConsents? row, CampApplication application,
        IOrganizerPrivacyPolicyRepository policies, CancellationToken cancellationToken)
    {
        if (row is null) return [];
        var revision = application.SubmittedAt is not null && NeedsPolicyRevision(row)
            ? await policies.GetRevisionAsync(application.Camp.OrganizerId, row.OrganizerPrivacyPolicyVersion, cancellationToken)
            : null;
        return Submissions(row, application, revision?.Content);
    }

    public static List<ConsentSubmission> Submissions(ApplicationConsents row, CampApplication application, string? policyText = null)
    {
        if (row.Evidence is { } evidence)
            return evidence.Submissions;
        if ((application.ResubmittedAt ?? application.SubmittedAt) is not { } sent)
            return [];

        // The old schema retained only accepted wording, never the active set or a copy of the full privacy policy.
        var answers = new List<ConsentAnswer>();
        if (row.DataProcessingConsent)
            answers.Add(new(new(ConsentKeys.DataProcessing, ApplicationFieldMode.Required, "Zpracování osobních údajů", "",
                row.DataProcessingConsentText ?? "", row.DataProcessingConsentVersion), true, row.DataProcessingConsentAt));
        if (row.CampTermsConsent && row.CampTermsSnapshot is { } terms)
            answers.Add(new(new(ConsentKeys.Terms, ApplicationFieldMode.Required, "Podmínky účasti", "", terms, 0), true, row.CampTermsConsentAt));
        if (row.OrganizerPrivacyPolicyConsent)
            answers.Add(new(new(ConsentKeys.PrivacyPolicy, ApplicationFieldMode.Required, "Zásady ochrany osobních údajů pořadatele",
                row.OrganizerPrivacyPolicyConsentText ?? "", policyText ?? "", row.OrganizerPrivacyPolicyConsentTextVersion, row.OrganizerPrivacyPolicyVersion), true, row.OrganizerPrivacyPolicyConsentAt));
        return [new(sent, null, answers, IsLegacy: true)];
    }

    public static ParentFormSection Section(string title, List<ConsentAnswer> answers, bool legacy)
    {
        var fields = new List<ParentFormField>();
        if (answers.Count == 0)
            fields.Add(new("Souhlasy", legacy ? "Znění se nedochovalo." : "Žádný souhlas nebyl zapnutý."));
        foreach (var answer in answers)
        {
            var definition = answer.Definition;
            fields.Add(new(definition.Name, Result(answer, legacy)));
            if (definition.Description.Length > 0 && definition.Description != definition.Text)
                fields.Add(new("Potvrzení", definition.Description));
            if (definition.Text.Length > 0)
                fields.Add(new("Znění", definition.Text));
        }
        return new(title, fields);
    }

    /// <param name="markOptional">Only for the organizer. Parents read and sign the form, which marks the required consents alone, like the wizard.</param>
    public static string Result(ConsentAnswer answer, bool legacy, bool markOptional = false)
    {
        var d = answer.Definition;
        var value = answer.Accepted ? "Ano" : "Ne";
        if (answer.AcceptedAt is { } at) value += $" ({PragueTime.ToPragueTime(at):dd.MM.yyyy HH:mm})";
        if (!legacy && d.Mode == ApplicationFieldMode.Required) value += ", povinné";
        else if (!legacy && markOptional) value += ", nepovinné";
        if (d.Version > 0) value += $", verze {d.Version}";
        if (d.PolicyVersion > 0) value += $", zásady verze {d.PolicyVersion}";
        return value;
    }

    public static void SaveDraft(ApplicationConsents row, List<ConsentSubmission> previous, UpsertConsentsRequest request,
        List<ConsentDefinition> definitions, DateTime now)
    {
        var answers = definitions.Select(d =>
        {
            var accepted = d.Key switch
            {
                ConsentKeys.DataProcessing => request.DataProcessingConsent,
                ConsentKeys.PrivacyPolicy => request.OrganizerPrivacyPolicyConsent,
                ConsentKeys.Terms => request.CampTermsConsent,
                _ => request.CustomAnswers[d.Key],
            };
            return new ConsentAnswer(d, accepted, accepted ? AcceptedAt(row, d) ?? now : null);
        }).ToList();
        row.Evidence = new(answers, previous);

        SetLegacyColumns(row, answers);
    }

    private static void SetLegacyColumns(ApplicationConsents row, List<ConsentAnswer> answers)
    {
        // Keep the original columns in sync for existing readers. No wording, version or time for a refusal or a hidden field.
        var processing = answers.Find(a => a.Accepted && a.Definition.Key == ConsentKeys.DataProcessing);
        row.DataProcessingConsent = processing is not null;
        row.DataProcessingConsentAt = processing?.AcceptedAt;
        row.DataProcessingConsentVersion = processing?.Definition.Version ?? 0;
        row.DataProcessingConsentText = processing?.Definition.Text;
        var privacy = answers.Find(a => a.Accepted && a.Definition.Key == ConsentKeys.PrivacyPolicy);
        row.OrganizerPrivacyPolicyConsent = privacy is not null;
        row.OrganizerPrivacyPolicyConsentAt = privacy?.AcceptedAt;
        row.OrganizerPrivacyPolicyVersion = privacy?.Definition.PolicyVersion ?? 0;
        row.OrganizerPrivacyPolicyConsentTextVersion = privacy?.Definition.Version ?? 0;
        row.OrganizerPrivacyPolicyConsentText = privacy?.Definition.Description;
        var terms = answers.Find(a => a.Accepted && a.Definition.Key == ConsentKeys.Terms);
        row.CampTermsConsent = terms is not null;
        row.CampTermsConsentAt = terms?.AcceptedAt;
        row.CampTermsSnapshot = terms?.Definition.Text;
    }

    private static DateTime? AcceptedAt(ApplicationConsents row, ConsentDefinition definition)
    {
        if (row.Evidence is { } evidence)
            return evidence.Answers.Find(a => a.Accepted && a.Definition == definition)?.AcceptedAt;
        return definition.Key switch
        {
            ConsentKeys.DataProcessing when row.DataProcessingConsent && row.DataProcessingConsentVersion == definition.Version
                && row.DataProcessingConsentText == definition.Text => row.DataProcessingConsentAt,
            ConsentKeys.PrivacyPolicy when row.OrganizerPrivacyPolicyConsent && row.OrganizerPrivacyPolicyVersion == definition.PolicyVersion
                && row.OrganizerPrivacyPolicyConsentTextVersion == definition.Version && row.OrganizerPrivacyPolicyConsentText == definition.Description => row.OrganizerPrivacyPolicyConsentAt,
            ConsentKeys.Terms when row.CampTermsConsent && row.CampTermsSnapshot == definition.Text => row.CampTermsConsentAt,
            _ => null,
        };
    }

    public static void Submit(ApplicationConsents row, List<ConsentSubmission> previous, List<ConsentDefinition> definitions, Guid parentId, DateTime now)
    {
        var answers = row.Evidence?.Answers ?? definitions.Select(d => new ConsentAnswer(d, true, AcceptedAt(row, d))).ToList();
        row.Evidence = new(answers, [.. previous, new(now, parentId, answers)]);
        SetLegacyColumns(row, answers);
        row.UpdatedAt = now;
    }
}
