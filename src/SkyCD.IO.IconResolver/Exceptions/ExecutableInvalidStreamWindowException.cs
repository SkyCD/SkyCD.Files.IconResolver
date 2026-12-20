namespace SkyCD.IO.IconResolver.Exceptions;

public sealed class ExecutableInvalidStreamWindowException()
    : ExecutableReadException("the stream window lies outside the readable image");
