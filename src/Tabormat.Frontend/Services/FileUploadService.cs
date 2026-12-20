using Tabormat.Frontend.ApiClient;
using Microsoft.AspNetCore.Components.Forms;

namespace Tabormat.Frontend.Services;

public class FileUploadService : IFileUploadService
{
    private readonly ITabormatApiClient _apiClient;

    private static readonly string[] ImageContentTypes = ["image/jpeg", "image/png"];

    public const long MaxImageSizeBytes = 5 * 1024 * 1024; // 5 MB

    public FileUploadService(ITabormatApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    public async Task<FileUploadResult> UploadLogoAsync(Guid organizerId, IBrowserFile file)
    {
        var validationError = ValidateFile(file, FileUploadType.Logo);
        if (validationError != null)
            return new FileUploadResult { Success = false, ErrorMessage = validationError };

        try
        {
            using var stream = file.OpenReadStream(MaxImageSizeBytes);
            using var fileParam = new FileParameter(stream, file.Name, file.ContentType);
            await _apiClient.UploadLogoAsync(organizerId, fileParam);
            return new FileUploadResult { Success = true };
        }
        catch (Exception ex)
        {
            return new FileUploadResult { Success = false, ErrorMessage = GetUploadErrorMessage(ex) };
        }
    }

    public async Task<FileUploadResult> UploadLogoAsync(Guid organizerId, byte[] data, string fileName, string contentType)
    {
        try
        {
            using var stream = new MemoryStream(data);
            using var fileParam = new FileParameter(stream, fileName, contentType);
            await _apiClient.UploadLogoAsync(organizerId, fileParam);
            return new FileUploadResult { Success = true };
        }
        catch (Exception ex)
        {
            return new FileUploadResult { Success = false, ErrorMessage = GetUploadErrorMessage(ex) };
        }
    }

    public async Task<FileUploadResult> UploadCampPhotoAsync(Guid campId, IBrowserFile file)
    {
        var validationError = ValidateFile(file, FileUploadType.CampPhoto);
        if (validationError != null)
            return new FileUploadResult { Success = false, ErrorMessage = validationError };

        try
        {
            using var stream = file.OpenReadStream(MaxImageSizeBytes);
            using var fileParam = new FileParameter(stream, file.Name, file.ContentType);
            await _apiClient.UploadPhotoAsync(campId, fileParam);
            return new FileUploadResult { Success = true };
        }
        catch (Exception ex)
        {
            return new FileUploadResult { Success = false, ErrorMessage = GetUploadErrorMessage(ex) };
        }
    }

    public async Task<FileUploadResult> UploadCampPhotoAsync(Guid campId, byte[] data, string fileName, string contentType)
    {
        try
        {
            using var stream = new MemoryStream(data);
            using var fileParam = new FileParameter(stream, fileName, contentType);
            await _apiClient.UploadPhotoAsync(campId, fileParam);
            return new FileUploadResult { Success = true };
        }
        catch (Exception ex)
        {
            return new FileUploadResult { Success = false, ErrorMessage = GetUploadErrorMessage(ex) };
        }
    }

    public string? ValidateFile(IBrowserFile file, FileUploadType uploadType)
    {
        if (file == null)
            return "Nebyl vybrán žádný soubor.";

        if (string.IsNullOrWhiteSpace(file.ContentType) || !ImageContentTypes.Contains(file.ContentType, StringComparer.OrdinalIgnoreCase))
            return "Nepodporovaný typ souboru. Povolené typy: JPG, PNG.";

        if (file.Size <= 0)
            return "Soubor je prázdný.";

        if (file.Size > MaxImageSizeBytes)
            return $"Soubor je příliš velký. Maximální velikost: {MaxImageSizeBytes / (1024 * 1024)} MB.";

        return null;
    }

    internal static string GetUploadErrorMessage(Exception ex)
    {
        if (ApiServerError.TryGetMessage(ex) is { } serverMessage)
            return serverMessage;

        if (ex is ApiException<ProblemDetails> { Result: { } problem } && !string.IsNullOrWhiteSpace(problem.Title))
            return problem.Title;

        if (ex is ApiException apiEx)
        {
            return apiEx.StatusCode switch
            {
                400 => "Neplatný soubor. Zkontrolujte typ a velikost souboru.",
                401 => "Pro nahrání souboru musíte být přihlášeni.",
                403 => "Nemáte oprávnění k nahrání souboru.",
                404 => "Cílový záznam nebyl nalezen.",
                413 => "Soubor je příliš velký.",
                _ => "Nahrání souboru se nezdařilo. Zkuste to prosím znovu."
            };
        }

        if (ex is HttpRequestException)
            return ApiServerError.ConnectionFailed;

        if (ex is TaskCanceledException)
            return "Nahrávání bylo zrušeno nebo vypršel časový limit.";

        return ApiServerError.Unexpected;
    }
}
