using System.Net.Http;

namespace SkyCD.IO.IconResolver.Exceptions;

/// <summary>The server response did not match the requested executable byte range.</summary>
public sealed class ExecutableInvalidHttpRangeResponseException()
    : HttpRequestException("The executable server did not return the requested partial response.");
