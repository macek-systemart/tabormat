using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Průchod přihláškou přes skutečné API: pořadatel se zásadami otevře tábor, rodič vyplní a odešle přihlášku.
/// </summary>
public static class CampFlow
{
    /// <summary>Platné rodné číslo (10. 5. 2014, dělitelné 11).</summary>
    public const string ValidBirthNumber = "140510/1005";

    public static async Task SetPrivacyPolicyAsync(this ApiSession organizer)
    {
        var response = await organizer.Client.PutAsJsonAsync(
            $"/api/organizers/{organizer.OrganizerId}/privacy-policy",
            new UpdateOrganizerPrivacyPolicyRequest { Content = new string('Z', 150) });
        await EnsureAsync(response, HttpStatusCode.OK, "privacy policy");
    }

    /// <summary>Obviously invented consent texts (Tabormat ships no wording); version 1 of each after the first save.</summary>
    public static readonly UpdateOrganizerConsentTextsRequest ConsentTexts = new()
    {
        DataProcessingText = "Ukázkový text souhlasu se zpracováním osobních údajů (IT) – není právní vzor.",
        PrivacyPolicyConsentText = "Ukázkový text potvrzení zásad ochrany osobních údajů (IT) – není právní vzor.",
        SelfDepartureText = "Ukázkový text souhlasu se samostatným odjezdem dítěte (IT) – není právní vzor.",
    };

    public static async Task SetConsentTextsAsync(this ApiSession organizer, UpdateOrganizerConsentTextsRequest? texts = null)
    {
        var response = await organizer.Client.PutAsJsonAsync($"/api/organizers/{organizer.OrganizerId}/consent-texts", texts ?? ConsentTexts);
        await EnsureAsync(response, HttpStatusCode.OK, "consent texts");
    }

    /// <summary>Saves the invented privacy policy and consent texts: the organizer may open a registration.</summary>
    public static async Task SetLegalTextsAsync(this ApiSession organizer)
    {
        await organizer.SetPrivacyPolicyAsync();
        await organizer.SetConsentTextsAsync();
    }

    /// <summary>Pořadatel se zásadami zpracování osobních údajů a texty souhlasů — smí otevřít registraci.</summary>
    public static async Task<ApiSession> RegisterReadyOrganizerAsync(this TabormatApiFactory factory)
    {
        var organizer = await factory.RegisterOrganizerAsync();
        await organizer.SetLegalTextsAsync();
        return organizer;
    }

    public static async Task<Guid> CreateCampAsync(this ApiSession organizer, Action<CreateCampRequest>? configure = null)
    {
        var request = new CreateCampRequest
        {
            Name = $"IT tábor {Guid.NewGuid():N}",
            StartDate = DateTime.UtcNow.Date.AddMonths(3),
            EndDate = DateTime.UtcNow.Date.AddMonths(3).AddDays(7),
            Capacity = 30,
            Price = 3000m,
            RequireBirthNumber = true,
        };
        configure?.Invoke(request);
        var response = await organizer.Client.PostAsJsonAsync("/api/camps", request);
        await EnsureAsync(response, HttpStatusCode.Created, "create camp");
        return (await response.Content.ReadFromJsonAsync<CreateCampResponse>())!.CampId;
    }

    public static Task<HttpResponseMessage> SetRegistrationAsync(this ApiSession organizer, Guid campId, bool isOpen) =>
        organizer.Client.PatchAsJsonAsync($"/api/camps/{campId}/registration", new ToggleRegistrationRequest { IsOpen = isOpen });

    public static async Task<Guid> CreateOpenCampAsync(this ApiSession organizer, Action<CreateCampRequest>? configure = null)
    {
        var campId = await organizer.CreateCampAsync(configure);
        await EnsureAsync(await organizer.SetRegistrationAsync(campId, true), HttpStatusCode.OK, "open registration");
        return campId;
    }

    public static async Task<Guid> CreateRequiredDocumentAsync(
        this ApiSession organizer, Guid campId, bool submissionRequired, string name = "Potvrzení od lékaře")
    {
        var response = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/required-documents", new CreateRequiredDocumentRequest
        {
            Name = name,
            SubmissionRequired = submissionRequired,
        });
        await EnsureAsync(response, HttpStatusCode.Created, "required document");
        return (await response.Content.ReadFromJsonAsync<RequiredDocumentResponse>())!.Id;
    }

    public static Task<HttpResponseMessage> CreateDraftResponseAsync(this ApiSession parent, Guid campId) =>
        parent.Client.PostAsync($"/api/camps/{campId}/applications", null);

    public static async Task<Guid> CreateDraftAsync(this ApiSession parent, Guid campId)
    {
        var response = await parent.CreateDraftResponseAsync(campId);
        await EnsureAsync(response, HttpStatusCode.Created, "create application");
        return (await response.Content.ReadFromJsonAsync<CreateApplicationResponse>())!.ApplicationId;
    }

    public static async Task PutChildAsync(this ApiSession parent, Guid applicationId, string firstName = "Tomáš")
    {
        var response = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/child", new UpsertChildInfoRequest
        {
            FirstName = firstName,
            LastName = "Testovací",
            Nationality = "CZ",
            BirthNumber = ValidBirthNumber,
            Gender = Gender.Male,
            HealthInsuranceCompanyOther = "VZP",
        });
        await EnsureAsync(response, HttpStatusCode.OK, "child");
    }

    public static async Task PutGuardianAsync(this ApiSession parent, Guid applicationId)
    {
        var response = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/guardians", new UpsertGuardiansRequest
        {
            PrimaryGuardian = new PrimaryGuardianRequest
            {
                FirstName = "Jana",
                LastName = "Testovací",
                Relationship = Relationship.Mother,
                Email = parent.Email,
                Phone = "777123456",
                Address = "Testovací 1, Praha",
            },
        });
        await EnsureAsync(response, HttpStatusCode.OK, "guardians");
    }

    public static async Task<UpsertConsentsRequest> ConsentRequestAsync(this HttpClient client, Guid campId, bool campTerms = true)
    {
        var info = (await client.GetFromJsonAsync<CampPrivacyInfoResponse>($"/api/camps/{campId}/privacy-policy"))!;
        return new UpsertConsentsRequest
        {
            ConsentFingerprint = info.ConsentFingerprint,
            DataProcessingConsent = info.Definitions.Any(d => d.Key == ConsentKeys.DataProcessing),
            CampTermsConsent = campTerms && info.Definitions.Any(d => d.Key == ConsentKeys.Terms),
            OrganizerPrivacyPolicyConsent = info.Definitions.Any(d => d.Key == ConsentKeys.PrivacyPolicy),
            OrganizerPrivacyPolicyVersion = info.OrganizerPrivacyPolicyVersion,
            DataProcessingVersion = info.DataProcessingVersion,
            PrivacyPolicyConsentTextVersion = info.PrivacyPolicyConsentTextVersion,
            CustomAnswers = info.Definitions.Where(d => Guid.TryParse(d.Key, out _)).ToDictionary(d => d.Key, _ => true),
        };
    }

    public static async Task PutConsentsAsync(this ApiSession parent, Guid applicationId, bool campTerms = true, Guid? campId = null)
    {
        campId ??= (await parent.Client.GetFromJsonAsync<ApplicationDetailResponse>($"/api/applications/{applicationId}"))!.Camp.Id;
        var response = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/consents", await parent.Client.ConsentRequestAsync(campId.Value, campTerms));
        await EnsureAsync(response, HttpStatusCode.OK, "consents");
    }

    /// <summary>Draft s dítětem, zástupcem a souhlasy, připravený k odeslání.</summary>
    public static async Task<Guid> CreateFilledDraftAsync(this ApiSession parent, Guid campId, string childFirstName = "Tomáš")
    {
        var applicationId = await parent.CreateDraftAsync(campId);
        await parent.PutChildAsync(applicationId, childFirstName);
        await parent.PutGuardianAsync(applicationId);
        await parent.PutConsentsAsync(applicationId, campId: campId);
        return applicationId;
    }

    public static Task<HttpResponseMessage> SubmitResponseAsync(this ApiSession parent, Guid applicationId) =>
        parent.Client.PostAsync($"/api/applications/{applicationId}/submit", null);

    public static async Task<Guid> SubmitNewApplicationAsync(this ApiSession parent, Guid campId, string childFirstName = "Tomáš")
    {
        var applicationId = await parent.CreateFilledDraftAsync(campId, childFirstName);
        await EnsureAsync(await parent.SubmitResponseAsync(applicationId), HttpStatusCode.OK, "submit");
        return applicationId;
    }

    public static Task<HttpResponseMessage> SetStatusResponseAsync(
        this ApiSession organizer, Guid applicationId, ApplicationStatus newStatus, string? reason = null) =>
        organizer.Client.PatchAsJsonAsync($"/api/applications/{applicationId}/status", new UpdateApplicationStatusRequest
        {
            NewStatus = newStatus,
            RejectionReason = reason,
        });

    public static async Task WithDbAsync(this TabormatApiFactory factory, Func<TabormatDbContext, Task> action)
    {
        using var scope = factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>());
    }

    public static async Task<T> WithDbAsync<T>(this TabormatApiFactory factory, Func<TabormatDbContext, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>());
    }

    public static async Task<bool> IsBlockingRequestAsync(this TabormatDbContext db, Task pending)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && !pending.IsCompleted)
        {
            var blocked = await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM pg_locks WHERE NOT granted AND pg_backend_pid() = ANY(pg_blocking_pids(pid))) AS "Value"
                """).SingleAsync();
            if (blocked) return true;
            await Task.Delay(50);
        }
        return false;
    }

    public static async Task<string?> ErrorAsync(this HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        try
        {
            using var json = JsonDocument.Parse(body);
            foreach (var property in json.RootElement.EnumerateObject())
            {
                if (string.Equals(property.Name, "error", StringComparison.OrdinalIgnoreCase))
                {
                    return property.Value.GetString();
                }
            }
        }
        catch (JsonException)
        {
        }
        return body;
    }

    public static async Task EnsureAsync(HttpResponseMessage response, HttpStatusCode expected, string step)
    {
        if (response.StatusCode != expected)
        {
            Assert.Fail($"{step}: očekáváno {(int)expected}, vráceno {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }
    }
}
