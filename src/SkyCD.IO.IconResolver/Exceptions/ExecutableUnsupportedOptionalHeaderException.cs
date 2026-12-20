namespace SkyCD.IO.IconResolver.Exceptions;

public sealed class ExecutableUnsupportedOptionalHeaderException()
    : ExecutableReadException("the optional header is not supported");
