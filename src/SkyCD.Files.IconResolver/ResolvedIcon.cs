using System;

namespace SkyCD.Files.IconResolver;

/// <summary>A resolved icon with its encoded file data and format.</summary>
public sealed record ResolvedIcon(IconFileFormat Format, ReadOnlyMemory<byte> Data);
