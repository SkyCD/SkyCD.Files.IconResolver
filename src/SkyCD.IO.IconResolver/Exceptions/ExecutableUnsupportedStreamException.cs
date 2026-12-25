using System;

namespace SkyCD.IO.IconResolver.Exceptions;

/// <summary>The source stream does not support reading and seeking.</summary>
public sealed class ExecutableUnsupportedStreamException()
    : NotSupportedException("Executable icon extraction requires a readable, seekable stream.");
