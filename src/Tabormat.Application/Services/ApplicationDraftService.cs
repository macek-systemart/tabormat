using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;

namespace Tabormat.Application.Services;

/// <summary>
/// The parent's unsent drafts (B-023). The wizard restores the newest draft of the camp; "Začít znovu" deletes it here,
/// so a discarded draft neither comes back next time nor counts towards the limit of open drafts per camp
/// (<see cref="ApplicationLifecycleService.MaxOpenDraftsPerCamp"/>), and its files (possibly health data) do not stay
/// on disk.
/// </summary>
public class ApplicationDraftService : IApplicationDraftService
{
    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationDocumentRepository _documentRepository;
    private readonly ICustomFieldValueRepository _customFieldValueRepository;
    private readonly IFileStorageService _fileStorageService;

    public ApplicationDraftService(
        IApplicationRepository applicationRepository,
        IApplicationDocumentRepository documentRepository,
        ICustomFieldValueRepository customFieldValueRepository,
        IFileStorageService fileStorageService)
    {
        _applicationRepository = applicationRepository;
        _documentRepository = documentRepository;
        _customFieldValueRepository = customFieldValueRepository;
        _fileStorageService = fileStorageService;
    }

    public async Task<(string? Error, int StatusCode)> DeleteDraftAsync(
        Guid applicationId,
        Guid parentUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default)
    {
        var application = await _applicationRepository.GetByIdAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (ResourceAccess.ApplicationNotFound, 404);
        }

        // Ownership before the state: a foreign caller (and the admin, D-050) learns nothing about the application.
        var access = ResourceAccess.ForApplicationWrite(application, new Caller(parentUserId, isAdmin),
            "Nemáte oprávnění smazat tuto přihlášku.");
        if (access.IsDenied)
        {
            return (access.Error, access.StatusCode);
        }

        if (application.SubmittedAt is not null)
        {
            return ("Odeslanou přihlášku nelze smazat, můžete ji jen zrušit.", 409);
        }

        var documents = await _documentRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var answers = await _customFieldValueRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var files = documents.Select(d => d.StoragePath)
            .Concat(answers.Select(v => v.FileValue))
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!)
            .Distinct()
            .ToList();

        // The rows of the draft (child, guardians, consents, answers, documents) go with it (cascade).
        _applicationRepository.Remove(application);
        await _applicationRepository.SaveChangesAsync(cancellationToken);

        // Only once the rows are gone, so a failed save never leaves rows without their files.
        foreach (var file in files)
        {
            await _fileStorageService.DeleteFileAsync(file, cancellationToken);
        }

        return (null, 204);
    }
}
