using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.IO.IconResolver.Exceptions;
using Xunit;

namespace SkyCD.IO.IconResolver.Tests;

public sealed class ExecutableHttpTests
{
    [Fact]
    public async Task HttpExtractionRejectsAFullResponse()
    {
        using var client = new HttpClient(new FullResponse());
        await using var frames = FileIconResolver.ExtractExecutableIconFramesAsync(
            client, new Uri("https://example.test/installer.exe"), 4096, 1).GetAsyncEnumerator();

        await Assert.ThrowsAsync<ExecutableInvalidHttpRangeResponseException>(async () => { await frames.MoveNextAsync(); });
    }

    [Fact]
    public async Task HttpIconGroupExtractionRejectsAFullResponse()
    {
        using var client = new HttpClient(new FullResponse());
        await Assert.ThrowsAsync<ExecutableInvalidHttpRangeResponseException>(() => FileIconResolver.ExtractExecutableIconAsync(
            client, new Uri("https://example.test/installer.exe")));
    }

    private sealed class FullResponse : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[4096]) });
    }
}
