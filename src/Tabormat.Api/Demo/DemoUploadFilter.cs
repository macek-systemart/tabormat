using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Tabormat.Api.Demo;

/// <summary>
/// The uploads of the public demo (a global filter of the controllers, registered only on a demo by <see cref="DemoModeExtensions.AddDemoGuards"/>): every
/// file of a form must be a PDF, a JPG or a PNG of at most 2 MB (<see cref="DemoUploadSniff"/>), whatever the endpoint accepts elsewhere, so the attachments
/// of a bulk e-mail and of a reply from the mail, which bypass the storage of the files, are held too. A resource filter, so it reads the form before the
/// model binding, with a limit per file: a file over it is a 413, a file of another type a 400, both with the Czech <c>error</c>. The form read here is the
/// one the binding takes. It runs after <c>[DemoBlocked]</c> (order 1), so a refused endpoint reads no body at all.
/// </summary>
public sealed class DemoUploadFilter : IAsyncResourceFilter
{
    /// <summary>The order among the filters: after <c>[DemoBlocked]</c> (order 0).</summary>
    public const int Order = 1;

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (!request.HasFormContentType)
        {
            await next();
            return;
        }

        IFormCollection form;
        try
        {
            // One byte over the limit is still read, so a file of exactly 2 MB passes the reader and the check below decides.
            form = await request.ReadFormAsync(
                new FormOptions { MultipartBodyLengthLimit = DemoUploadSniff.MaxFileSize + 1 }, context.HttpContext.RequestAborted);
        }
        catch (Exception ex) when (ex is InvalidDataException or BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge })
        {
            context.Result = Refusal(StatusCodes.Status413PayloadTooLarge);
            return;
        }

        var header = new byte[DemoUploadSniff.HeaderLength];
        foreach (var file in form.Files)
        {
            int read;
            await using (var stream = file.OpenReadStream())
            {
                read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, context.HttpContext.RequestAborted);
            }

            if (!DemoUploadSniff.IsAllowed(file.FileName, file.Length, header.AsSpan(0, read)))
            {
                context.Result = Refusal(StatusCodes.Status400BadRequest);
                return;
            }
        }

        await next();
    }

    private static ObjectResult Refusal(int statusCode) =>
        new(new { error = DemoUploadSniff.RejectedMessage }) { StatusCode = statusCode };
}
