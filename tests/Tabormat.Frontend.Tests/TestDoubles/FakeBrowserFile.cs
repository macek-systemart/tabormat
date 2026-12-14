using Microsoft.AspNetCore.Components.Forms;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// <see cref="IBrowserFile"/> with a declared size: without <c>content</c> it reads as <see cref="Size"/> zero bytes,
/// allocated only when opened, so a test can offer a 20 MB file that the page rejects without allocating it. <see cref="OpenReadStream"/> enforces <c>maxAllowedSize</c> like the
/// real browser file. Hand it to a page through the public <c>InputFile.OnChange</c> parameter
/// (<see cref="InputFileChangeEventArgs"/>).
/// </summary>
public sealed class FakeBrowserFile : IBrowserFile
{
    private readonly byte[]? _content;

    public FakeBrowserFile(string name, string contentType, long size, byte[]? content = null)
    {
        Name = name;
        ContentType = contentType;
        Size = content?.Length ?? size;
        LastModified = new DateTimeOffset(2026, 7, 1, 8, 0, 0, TimeSpan.Zero);
        _content = content;
    }

    public string Name { get; }
    public DateTimeOffset LastModified { get; }
    public long Size { get; }
    public string ContentType { get; }

    /// <summary>
    /// Simulates Blazor's InputFile leaving the DOM or resetting its file map on a later selection: the browser-side
    /// file reference is gone and reading it fails like the real JS interop does.
    /// </summary>
    public bool Detached { get; set; }

    public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default)
    {
        if (Detached)
        {
            throw new InvalidOperationException("There is no file with ID 1.");
        }

        if (Size > maxAllowedSize)
        {
            throw new IOException($"Supplied file with size {Size} bytes exceeds the maximum of {maxAllowedSize} bytes.");
        }

        return new MemoryStream(_content ?? new byte[Size]);
    }
}
