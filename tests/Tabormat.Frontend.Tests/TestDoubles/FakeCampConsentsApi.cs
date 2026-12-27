using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.TestDoubles;

public class FakeCampConsentsApi : FakeTabormatApiClientBase
{
    public List<ConsentRevisionResponse> Library { get; } = [];
    public bool TextsRequested { get; private set; }
    public Guid? RequestedOrganizer { get; private set; }
    public CreateConsentRevisionRequest? Sent { get; private set; }
    public bool Offline { get; set; }

    public override Task<OrganizerConsentTextsResponse> GetOrganizerConsentTextsAsync(Guid organizerId, CancellationToken cancellationToken = default)
    {
        TextsRequested = true;
        return Task.FromResult(new OrganizerConsentTextsResponse());
    }

    public override Task<ICollection<ConsentRevisionResponse>> ListConsentRevisionsAsync(Guid organizerId, CancellationToken cancellationToken = default)
    {
        RequestedOrganizer = organizerId;
        if (Offline) throw new HttpRequestException();
        return Task.FromResult<ICollection<ConsentRevisionResponse>>(Library);
    }

    public override Task<ConsentRevisionResponse> CreateConsentRevisionAsync(Guid organizerId, CreateConsentRevisionRequest body, CancellationToken cancellationToken = default)
    {
        Sent = body;
        if (Offline) throw new HttpRequestException();
        var previous = Library.SingleOrDefault(r => r.RevisionId == body.PreviousRevisionId);
        var item = new ConsentRevisionResponse(Guid.NewGuid(), previous?.TemplateId ?? Guid.NewGuid(),
            (previous?.Version ?? 0) + 1, body.Name, body.Description, body.Text);
        Library.Add(item);
        return Task.FromResult(item);
    }
}
