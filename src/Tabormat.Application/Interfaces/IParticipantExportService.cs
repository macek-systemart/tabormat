namespace Tabormat.Application.Interfaces;

public interface IParticipantExportService
{
    Task<(byte[]? CsvData, string? Error, int StatusCode)> ExportParticipantsCsvAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        string? status,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        string sortBy,
        List<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default);

    Task<(byte[]? ExcelData, string? Error, int StatusCode)> ExportParticipantsExcelAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        string? status,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        string sortBy,
        List<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default);

    Task<(byte[]? ZipData, string? Error, int StatusCode)> ExportPrintFormsZipAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        List<Guid> applicationIds,
        CancellationToken cancellationToken = default);
}
