using System.Globalization;

namespace Tabormat.Frontend.Services;

/// <summary>
/// The size of a file for the user: „512 B“, „1,5 KB“, „2,3 MB“ (one decimal, binary units; audit A22), always with the
/// Czech decimal comma — the organizer's application documents wrote „1.5 KB“ until D-070 unified it.
/// </summary>
public static class FileSize
{
    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");

    public static string Format(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return string.Format(Czech, "{0:F1} KB", bytes / 1024.0);
        return string.Format(Czech, "{0:F1} MB", bytes / (1024.0 * 1024.0));
    }
}
