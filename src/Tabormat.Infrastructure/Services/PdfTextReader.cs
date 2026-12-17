using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Tabormat.Infrastructure.Services;

/// <summary>
/// The text of a PDF, read from a file a stranger may have sent (an attachment of a mail). A few hundred bytes of a PDF can claim gigabytes of memory in more ways than can be listed (a packed stream, the
/// size of a picture, a table of objects, forms drawn inside forms), and the library cannot be stopped while it reads. So the file is read in a process of its own (<see cref="PdfTextCommand"/>) with a memory
/// of at most <see cref="MaxMemoryMB"/> MB that is killed after <see cref="Timeout"/>: whatever the file does ends with that process and never with the instance.
/// </summary>
internal static class PdfTextReader
{
    public const int MaxConcurrentReads = 2;

    public const int MaxMemoryMB = 256;

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private static readonly SemaphoreSlim Concurrency = new(MaxConcurrentReads, MaxConcurrentReads);

    /// <summary>
    /// The text in reading order, whether it is not whole, and the number of pages; no text (null) when the file is broken, encrypted or reading it took too long or too much memory. A scan has an empty text.
    /// </summary>
    public static Task<(string? Text, bool Truncated, int? Pages)> ReadAsync(byte[] content, int maxLength, CancellationToken cancellationToken) =>
        ReadAsync(content, maxLength, Timeout, cancellationToken);

    internal static async Task<(string? Text, bool Truncated, int? Pages)> ReadAsync(byte[] content, int maxLength, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (!await Concurrency.WaitAsync(timeout, cancellationToken))
        {
            return (null, false, null);
        }

        try
        {
            return PdfTextCommand.ParseOutput(await RunAsync(content, maxLength, timeout, cancellationToken));
        }
        finally
        {
            Concurrency.Release();
        }
    }

    // The output of the process, null when it has none to give: it failed, ran out of memory or was killed.
    private static async Task<string?> RunAsync(byte[] content, int maxLength, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var process = new Process { StartInfo = StartInfo(maxLength) };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        process.Start();
        try
        {
            limit.CancelAfter(timeout);
            // Nothing of the file is logged, so what the process complains about is thrown away.
            process.BeginErrorReadLine();
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            await process.StandardInput.BaseStream.WriteAsync(content, limit.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(limit.Token);
            return process.ExitCode == 0 ? await output : null;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    internal static ProcessStartInfo StartInfo(int maxLength)
    {
        // The host of .NET this process runs on: <root>/shared/Microsoft.NETCore.App/<version>/ is the directory of its runtime.
        var host = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
        var info = new ProcessStartInfo(host)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Tabormat.Api.dll"));
        info.ArgumentList.Add(PdfTextCommand.Name);
        info.ArgumentList.Add(maxLength.ToString(CultureInfo.InvariantCulture));
        // Hexadecimal, as the runtime reads it; the settings of the garbage collector of the web server are not for one short read.
        info.Environment["DOTNET_GCHeapHardLimit"] = (MaxMemoryMB * 1024L * 1024L).ToString("X", CultureInfo.InvariantCulture);
        info.Environment["DOTNET_gcServer"] = "0";
        info.Environment["DOTNET_gcConcurrent"] = "0";
        info.Environment["DOTNET_EnableDiagnostics"] = "0";
        return info;
    }
}
