using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.ApiClient;

/// <summary>
/// The only hand-written client operation (B-001). The generated <c>UploadExternalInvoiceAsync</c> cannot be used for
/// the multipart invoice upload: NSwag types the decimal <c>amount</c> as <c>double</c>, sends <c>dueDate</c> as a
/// date-time instead of the plain calendar date (a time or offset can move the due date to another day on the UTC
/// server, see TabormatApiClientUploadTests) and throws <see cref="ArgumentNullException"/> when the optional
/// <c>variableSymbol</c> is null.
/// </summary>
public partial interface ITabormatApiClient
{
    /// <summary>POST api/Applications/{applicationId}/invoices/upload — external invoice PDF with its metadata.</summary>
    Task<UploadExternalInvoiceResponse> UploadInvoiceWithFileAsync(
        Guid applicationId,
        FileParameter file,
        decimal amount,
        DateTime dueDate,
        string? variableSymbol = null,
        bool replace = false,
        CancellationToken cancellationToken = default);
}

public partial class TabormatApiClient
{
    public virtual async Task<UploadExternalInvoiceResponse> UploadInvoiceWithFileAsync(
        Guid applicationId,
        FileParameter file,
        decimal amount,
        DateTime dueDate,
        string? variableSymbol = null,
        bool replace = false,
        CancellationToken cancellationToken = default)
    {
        var client_ = _httpClient;
        var disposeClient_ = false;

        try
        {
            using var request_ = new HttpRequestMessage();
            var boundary_ = Guid.NewGuid().ToString();
            var content_ = new MultipartFormDataContent(boundary_);
            content_.Headers.Remove("Content-Type");
            content_.Headers.TryAddWithoutValidation("Content-Type", "multipart/form-data; boundary=" + boundary_);

            if (file is null)
            {
                throw new ArgumentNullException(nameof(file));
            }

            var content_file_ = new StreamContent(file.Data);
            if (!string.IsNullOrWhiteSpace(file.ContentType))
            {
                content_file_.Headers.ContentType =
                    System.Net.Http.Headers.MediaTypeHeaderValue.Parse(file.ContentType);
            }

            content_.Add(content_file_, "file", file.FileName ?? "file");
            content_.Add(new StringContent(amount.ToString(System.Globalization.CultureInfo.InvariantCulture)), "amount");
            // Date only: a round-trip ("O") value of a Local DateTime carries the browser offset and the UTC server
            // would store the previous day.
            content_.Add(new StringContent(dueDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)), "dueDate");

            if (variableSymbol is not null)
            {
                content_.Add(new StringContent(variableSymbol), "variableSymbol");
            }

            content_.Add(new StringContent(replace.ToString().ToLowerInvariant()), "replace");

            request_.Content = content_;
            request_.Method = HttpMethod.Post;
            request_.Headers.Accept.Add(System.Net.Http.Headers.MediaTypeWithQualityHeaderValue.Parse("application/json"));

            var urlBuilder_ = new System.Text.StringBuilder();
            urlBuilder_.Append("api/Applications/");
            urlBuilder_.Append(Uri.EscapeDataString(ConvertToString(applicationId, System.Globalization.CultureInfo.InvariantCulture)));
            urlBuilder_.Append("/invoices/upload");

            PrepareRequest(client_, request_, urlBuilder_);

            var url_ = urlBuilder_.ToString();
            request_.RequestUri = new Uri(url_, UriKind.RelativeOrAbsolute);

            PrepareRequest(client_, request_, url_);

            var response_ = await client_.SendAsync(
                request_,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            var disposeResponse_ = true;
            try
            {
                var headers_ = new Dictionary<string, IEnumerable<string>>();
                foreach (var item_ in response_.Headers)
                {
                    headers_[item_.Key] = item_.Value;
                }

                if (response_.Content is not null && response_.Content.Headers is not null)
                {
                    foreach (var item_ in response_.Content.Headers)
                    {
                        headers_[item_.Key] = item_.Value;
                    }
                }

                ProcessResponse(client_, response_);

                var status_ = (int)response_.StatusCode;
                if (status_ == 201)
                {
                    var objectResponse_ = await ReadObjectResponseAsync<UploadExternalInvoiceResponse>(
                        response_, headers_, cancellationToken).ConfigureAwait(false);

                    if (objectResponse_.Object is null)
                    {
                        throw new ApiException(
                            "Response was null which was not expected.",
                            status_,
                            objectResponse_.Text,
                            headers_,
                            null);
                    }

                    return objectResponse_.Object;
                }

                if (status_ == 400)
                {
                    var objectResponse_ = await ReadObjectResponseAsync<ProblemDetails>(
                        response_, headers_, cancellationToken).ConfigureAwait(false);

                    if (objectResponse_.Object is null)
                    {
                        throw new ApiException(
                            "Response was null which was not expected.",
                            status_,
                            objectResponse_.Text,
                            headers_,
                            null);
                    }

                    throw new ApiException<ProblemDetails>("Bad Request", status_, objectResponse_.Text, headers_, objectResponse_.Object, null);
                }

                if (status_ == 403)
                {
                    var objectResponse_ = await ReadObjectResponseAsync<ProblemDetails>(
                        response_, headers_, cancellationToken).ConfigureAwait(false);

                    if (objectResponse_.Object is null)
                    {
                        throw new ApiException(
                            "Response was null which was not expected.",
                            status_,
                            objectResponse_.Text,
                            headers_,
                            null);
                    }

                    throw new ApiException<ProblemDetails>("Forbidden", status_, objectResponse_.Text, headers_, objectResponse_.Object, null);
                }

                if (status_ == 404)
                {
                    var objectResponse_ = await ReadObjectResponseAsync<ProblemDetails>(
                        response_, headers_, cancellationToken).ConfigureAwait(false);

                    if (objectResponse_.Object is null)
                    {
                        throw new ApiException(
                            "Response was null which was not expected.",
                            status_,
                            objectResponse_.Text,
                            headers_,
                            null);
                    }

                    throw new ApiException<ProblemDetails>("Not Found", status_, objectResponse_.Text, headers_, objectResponse_.Object, null);
                }

                var responseData_ = response_.Content is null
                    ? null
                    : await ReadAsStringAsync(response_.Content, cancellationToken).ConfigureAwait(false);

                throw new ApiException(
                    "The HTTP status code of the response was not expected (" + status_ + ").",
                    status_,
                    responseData_,
                    headers_,
                    null);
            }
            finally
            {
                if (disposeResponse_)
                {
                    response_.Dispose();
                }
            }
        }
        finally
        {
            if (disposeClient_)
            {
                client_.Dispose();
            }
        }
    }
}
