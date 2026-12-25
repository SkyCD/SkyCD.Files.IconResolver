using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.IO.IconResolver.Exceptions;

namespace SkyCD.IO.IconResolver.Parsing;

internal sealed class ExecutableHttpRangeHandler(HttpClient client) : HttpMessageHandler
{
    private long length;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var forwarded = new HttpRequestMessage(request.Method, request.RequestUri);
        forwarded.Headers.Range = request.Headers.Range;
        forwarded.Headers.AcceptEncoding.ParseAdd("identity");
        using var response = await client.SendAsync(forwarded, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        var contentLength = GetHeadContentLength(request, response);
        if (contentLength > 0)
        {
            length = contentLength;
            var metadata = new HttpResponseMessage(response.StatusCode) { Content = new ByteArrayContent([]) };
            metadata.Content.Headers.ContentLength = length;
            return metadata;
        }

        var (range, byteCount) = ValidatePartialResponse(request, response);
        var bytes = new byte[byteCount];
        using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await body.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        var partial = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(bytes) };
        partial.Content.Headers.ContentRange = range;
        return partial;
    }

    private static long GetHeadContentLength(HttpRequestMessage request, HttpResponseMessage response)
    {
        if (request.Method != HttpMethod.Head || !response.IsSuccessStatusCode)
        {
            return 0;
        }

        return response.Content.Headers.ContentLength.GetValueOrDefault();
    }

    private (ContentRangeHeaderValue Range, int ByteCount) ValidatePartialResponse(
        HttpRequestMessage request, HttpResponseMessage response)
    {
        var requested = request.Headers.Range?.Ranges.SingleOrDefault();
        var actual = response.Content.Headers.ContentRange;
        if (response.StatusCode != HttpStatusCode.PartialContent || requested?.From is not long start ||
            requested.To is not long end || actual is not { Unit: "bytes" } ||
            actual.From != start || actual.To != end || actual.Length != length || end >= length ||
            response.Content.Headers.ContentLength != end - start + 1 ||
            response.Content.Headers.ContentEncoding.Count != 0)
        {
            throw new ExecutableInvalidHttpRangeResponseException();
        }

        return (actual, checked((int)(end - start + 1)));
    }
}
