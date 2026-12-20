using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Services;

public class CampRequiredDocumentService : ICampRequiredDocumentService
{
    private readonly TeamAccess? _team;
    private readonly ICampRequiredDocumentRepository _documentRepository;
    private readonly ICampRepository _campRepository;
    private readonly IApplicationRepository _applicationRepository;
    private readonly TimeProvider _timeProvider;

    public CampRequiredDocumentService(
        ICampRequiredDocumentRepository documentRepository,
        ICampRepository campRepository,
        IApplicationRepository applicationRepository,
        TimeProvider timeProvider,
        TeamAccess? team = null)
    {
        _team = team;
        _documentRepository = documentRepository;
        _campRepository = campRepository;
        _applicationRepository = applicationRepository;
        _timeProvider = timeProvider;
    }

    public async Task<(RequiredDocumentResponse? Response, string? Error, int StatusCode)> CreateAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CreateRequiredDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var (allowedFileTypes, typesError) = NormalizeAllowedFileTypes(request.AllowedFileTypes);
        if (typesError is not null)
        {
            return (null, typesError, 400);
        }

        var document = new CampRequiredDocument
        {
            Id = Guid.NewGuid(),
            CampId = campId,
            Name = request.Name,
            Description = request.Description,
            DocumentType = request.DocumentType,
            SubmissionRequired = request.SubmissionRequired,
            AllowedFileTypes = allowedFileTypes ?? ["pdf", "jpg", "png"],
            ValidityMonths = request.ValidityMonths,
            RequiresOriginal = request.RequiresOriginal,
            // The validity is counted from the issue date, so a type with a validity always asks for it.
            RequiresIssueDate = request.RequiresIssueDate || request.ValidityMonths is not null,
            CreatedAt = _timeProvider.GetUtcNow().UtcDateTime
        };

        await _documentRepository.AddAsync(document, cancellationToken);
        await _documentRepository.SaveChangesAsync(cancellationToken);

        var response = MapToResponse(document);
        return (response, null, 201);
    }

    public async Task<(List<RequiredDocumentResponse>? Response, string? Error, int StatusCode)> GetByCampIdAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null || !await ResourceAccess.CanReadCampDefinitionsAsync(camp, new Caller(userId, isAdmin, _team), _applicationRepository, cancellationToken))
        {
            return (null, "Akce nenalezena.", 404);
        }

        var documents = await _documentRepository.GetByCampIdAsync(campId, cancellationToken);
        var response = documents.Select(MapToResponse).ToList();
        return (response, null, 200);
    }

    public async Task<(RequiredDocumentResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid campId,
        Guid documentId,
        Guid userId,
        bool isAdmin,
        UpdateRequiredDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var document = await _documentRepository.GetByIdAsync(documentId, cancellationToken);
        if (document is null || document.CampId != campId)
        {
            return (null, "Požadovaný dokument nenalezen.", 404);
        }

        var (allowedFileTypes, typesError) = NormalizeAllowedFileTypes(request.AllowedFileTypes);
        if (typesError is not null)
        {
            return (null, typesError, 400);
        }

        document.Name = request.Name;
        document.Description = request.Description;
        document.DocumentType = request.DocumentType;
        document.SubmissionRequired = request.SubmissionRequired;
        document.AllowedFileTypes = allowedFileTypes ?? document.AllowedFileTypes;
        document.ValidityMonths = request.ValidityMonths;
        document.RequiresOriginal = request.RequiresOriginal;
        document.RequiresIssueDate = request.RequiresIssueDate || request.ValidityMonths is not null;

        await _documentRepository.SaveChangesAsync(cancellationToken);

        var response = MapToResponse(document);
        return (response, null, 200);
    }

    public async Task<(CampDocumentSettingsResponse? Response, string? Error, int StatusCode)> GetSettingsAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        return (new CampDocumentSettingsResponse { SendDocumentReceivedEmail = camp.SendDocumentReceivedEmail }, null, 200);
    }

    public async Task<(CampDocumentSettingsResponse? Response, string? Error, int StatusCode)> UpdateSettingsAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        UpdateCampDocumentSettingsRequest request,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (camp.SendDocumentReceivedEmail != request.SendDocumentReceivedEmail)
        {
            camp.SendDocumentReceivedEmail = request.SendDocumentReceivedEmail;
            camp.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;
            await _documentRepository.SaveChangesAsync(cancellationToken);
        }

        return (new CampDocumentSettingsResponse { SendDocumentReceivedEmail = camp.SendDocumentReceivedEmail }, null, 200);
    }

    public async Task<(string? Error, int StatusCode)> DeleteAsync(
        Guid campId,
        Guid documentId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return ("Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (access.Error, access.StatusCode);
        }

        var document = await _documentRepository.GetByIdAsync(documentId, cancellationToken);
        if (document is null || document.CampId != campId)
        {
            return ("Požadovaný dokument nenalezen.", 404);
        }

        if (await _documentRepository.HasUploadedDocumentsAsync(documentId, cancellationToken))
        {
            return ("K tomuto požadavku už rodiče nahráli dokumenty, proto ho nelze smazat. Můžete ho upravit, například zrušit jeho povinnost.", 409);
        }

        _documentRepository.Remove(document);
        await _documentRepository.SaveChangesAsync(cancellationToken);

        return (null, 204);
    }

    /// <summary>
    /// The organizer-chosen types must come from the fixed upload whitelist (B5). Spelling is normalised (".PDF " becomes
    /// "pdf"), which also fixes a type typed with a leading dot never matching an uploaded extension.
    /// </summary>
    private static (string[]? Types, string? Error) NormalizeAllowedFileTypes(string[]? requested)
    {
        if (requested is null)
        {
            return (null, null);
        }

        var types = requested.Select(DocumentFileTypes.Normalize).Where(t => t.Length > 0).Distinct().ToArray();
        var unsupported = types.FirstOrDefault(t => !DocumentFileTypes.IsSupported(t));
        return unsupported is null
            ? (types, null)
            : (null, $"Typ souboru '{unsupported}' není podporován. Povolené typy: {string.Join(", ", DocumentFileTypes.Extensions)}.");
    }

    private static RequiredDocumentResponse MapToResponse(CampRequiredDocument document)
    {
        return new RequiredDocumentResponse
        {
            Id = document.Id,
            CampId = document.CampId,
            Name = document.Name,
            Description = document.Description,
            DocumentType = document.DocumentType,
            SubmissionRequired = document.SubmissionRequired,
            AllowedFileTypes = document.AllowedFileTypes,
            ValidityMonths = document.ValidityMonths,
            RequiresOriginal = document.RequiresOriginal,
            RequiresIssueDate = document.RequiresIssueDate,
            CreatedAt = document.CreatedAt
        };
    }
}
