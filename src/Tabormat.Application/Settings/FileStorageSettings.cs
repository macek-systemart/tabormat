namespace Tabormat.Application.Settings;

public class FileStorageSettings
{
    public const string SectionName = "FileStorage";

    public string BasePath { get; set; } = "uploads";

    public long MaxFileSizeMB { get; set; } = 5;

    public long MaxFileSizeBytes => MaxFileSizeMB * 1024 * 1024;
}
