namespace Tabormat.Frontend.Services;

/// <summary>
/// File content read into memory right after the user picks it. An <c>IBrowserFile</c> can only be read while
/// its <c>InputFile</c> is in the DOM and until the next selection resets the input, so anything uploaded later
/// (wizard submit, e-mail send) must be buffered at selection time.
/// </summary>
public record BufferedFile(byte[] Data, string FileName, string ContentType);
