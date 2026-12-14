namespace Tabormat.Application.Security;

/// <summary>
/// Reads a stream whose size nobody vouches for (the body of an anonymous request, a document of a host a caller named) with a ceiling that is counted
/// while reading: a header that announces a length, or a limit that only some hosts enforce, is not a guarantee, and a chunked body has no length at all.
/// </summary>
public static class BoundedBody
{
    /// <summary>All the bytes of <paramref name="stream"/>, or null as soon as it turns out to hold more than <paramref name="maxBytes"/>.</summary>
    public static async Task<byte[]?> ReadAsync(Stream stream, int maxBytes, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
