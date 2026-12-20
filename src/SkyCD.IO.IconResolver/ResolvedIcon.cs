using System;

namespace SkyCD.IO.IconResolver;

/// <summary>A resolved icon with its encoded file data and format.</summary>
/// <param name="Format">The format used to interpret the encoded data.</param>
/// <param name="Data">The native icon file bytes or the system-provided icon representation.</param>
public sealed record ResolvedIcon(IconFileFormat Format, ReadOnlyMemory<byte> Data);
