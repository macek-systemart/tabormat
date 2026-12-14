namespace Tabormat.Application.Services;

/// <summary>
/// Soubory vlastních polí typu Soubor: název souboru pro zobrazení a stažení a Content-Type (výchozí omezení nahrání
/// jsou ve sdíleném <c>CustomFieldFileDefaults</c>). Původní název nahraného souboru se neukládá (na disk jde jen
/// <c>{guid}{přípona}</c>), proto je název odvozený z popisku pole a přípony uloženého souboru; cestu v úložišti
/// klient nikdy nedostane.
/// </summary>
public static class CustomFieldFile
{
    private const string FallbackBaseName = "soubor";

    private static readonly char[] ForbiddenFileNameChars = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pdf"] = "application/pdf",
        ["jpg"] = "image/jpeg",
        ["jpeg"] = "image/jpeg",
        ["png"] = "image/png",
        ["heic"] = "image/heic",
        ["doc"] = "application/msword",
        ["docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ["odt"] = "application/vnd.oasis.opendocument.text",
        ["xls"] = "application/vnd.ms-excel",
        ["xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ["txt"] = "text/plain",
    };

    /// <summary>Název souboru pro UI, exporty a Content-Disposition; <c>null</c>, když pole žádný soubor nemá.</summary>
    public static string? DisplayName(string? storedPath, string fieldLabel)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return null;
        }

        var baseName = Sanitize(fieldLabel).Trim().Trim('.');
        if (baseName.Length == 0)
        {
            baseName = FallbackBaseName;
        }

        return baseName + Sanitize(Path.GetExtension(storedPath));
    }

    /// <summary>Content-Type podle přípony uloženého souboru; neznámé (i aktivní typy jako html, svg) jsou <c>application/octet-stream</c>.</summary>
    public static string ContentType(string storedPath)
    {
        var extension = Path.GetExtension(storedPath).TrimStart('.');
        return ContentTypes.TryGetValue(extension, out var contentType) ? contentType : "application/octet-stream";
    }

    private static string Sanitize(string value) =>
        string.Create(value.Length, value, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                span[i] = char.IsControl(c) || Array.IndexOf(ForbiddenFileNameChars, c) >= 0 ? '_' : c;
            }
        });
}
