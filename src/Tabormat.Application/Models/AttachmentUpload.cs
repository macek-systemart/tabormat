namespace Tabormat.Application.Models;

/// <summary>
/// Soubor nahraný v požadavku bez vazby na ASP.NET (<c>IFormFile</c>): jméno, deklarovaný typ, délka a obsah, který se
/// otevře až při čtení.
/// </summary>
public sealed record AttachmentUpload(string FileName, string? ContentType, long Length, Func<Stream> OpenReadStream);
