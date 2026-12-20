namespace SkyCD.IO.IconResolver.Exceptions;

public sealed class ExecutableMissingPeSignatureException()
    : ExecutableReadException("the PE header signature is missing");
