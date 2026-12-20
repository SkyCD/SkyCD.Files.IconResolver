namespace SkyCD.IO.IconResolver.Exceptions;

public sealed class ExecutableSeekBeforeSourceException()
    : ExecutableReadException("the reader seeked before the start of the source");
