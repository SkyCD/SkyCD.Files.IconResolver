using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using FsPath = SkyCD.IO.FileSystem.Path;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using SkyCD.IO.IconResolver.Exceptions;
using SkyCD.IO.IconResolver.Models;
using SkyCD.IO.IconResolver.Parsing;

namespace SkyCD.IO.IconResolver;

/// <summary>Resolves native desktop icons and extracts icon groups from Windows PE files.</summary>
public static class FileIconResolver
{
    private static ConcurrentDictionary<(string Extension, int PixelSize), Lazy<ResolvedIcon?>> extensionIcons = new();

    // The operating system does not change during the lifetime of the process.
    // The internal setter allows tests to exercise a provider on a different platform.
    internal static IFileExtensionIconProvider? DesktopProvider { get; set; } = SelectDesktopProvider();
    /// <summary>Returns the shared generic blank-file icon as SVG artwork.</summary>
    public static ResolvedIcon GenericFileIcon { get; } = new(
        IconFileFormat.Svg,
        """
        <svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24">
          <path d="M5 2h10l4 4v16H5z" fill="#f8fafc" stroke="#64748b" stroke-width="1.5" stroke-linejoin="round"/>
          <path d="M15 2v4h4" fill="none" stroke="#64748b" stroke-width="1.5" stroke-linejoin="round"/>
        </svg>
        """u8.ToArray());

    /// <summary>Returns the desktop icon for a file type, or the generic file icon when unavailable.</summary>
    /// <remarks>
    /// Read <see cref="ResolvedIcon.Format"/> before decoding the data. AppKit supplies
    /// <see cref="IconFileFormat.Tiff"/> on macOS, the Windows Shell supplies <see cref="IconFileFormat.Ico"/>,
    /// and on Linux the format follows the original theme file, including TIFF when present.
    /// The fallback has SVG format and is independent of extension or requested size.
    /// The returned bytes are shared. The requested size is a selection hint.
    /// </remarks>
    public static ResolvedIcon ResolveExtension(string? extension, int pixelSize = 16)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pixelSize, 256);
        return ResolveDesktopExtension(FsPath.NormalizeExtension(extension), pixelSize) ?? GenericFileIcon;
    }

    /// <summary>Extracts the first usable icon group as an ICO file from a Windows PE file.</summary>
    public static async Task<ResolvedIcon?> ExtractExecutableIconAsync(
        string path, CancellationToken cancellationToken = default)
    {
        await foreach (var icon in ExtractExecutableIconsAsync(path, cancellationToken).ConfigureAwait(false))
        {
            return icon;
        }

        return null;
    }

    /// <summary>Enumerates usable embedded icon groups as ICO files in resource order.</summary>
    public static async IAsyncEnumerable<ResolvedIcon> ExtractExecutableIconsAsync(
        string path, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var file = File.OpenHandle(path, options: FileOptions.Asynchronous | FileOptions.RandomAccess);
        await foreach (var icon in ExtractExecutableIconsCoreAsync(
            RandomAccess.GetLength(file),
            (offset, buffer, token) => ReadFileRangeAsync(file, offset, buffer, token),
            cancellationToken).ConfigureAwait(false))
        {
            yield return icon;
        }
    }

    private static async ValueTask ReadFileRangeAsync(
        SafeFileHandle file, long offset, Memory<byte> buffer, CancellationToken token)
    {
        while (!buffer.IsEmpty)
        {
            var count = await RandomAccess.ReadAsync(file, buffer, offset, token).ConfigureAwait(false);
            if (count == 0)
            {
                throw new EndOfStreamException();
            }

            offset += count;
            buffer = buffer[count..];
        }
    }

    /// <summary>Extracts the first usable icon group as ICO bytes from a readable, seekable stream.</summary>
    /// <remarks>The stream remains open and its original position is preserved.</remarks>
    public static async Task<ResolvedIcon?> ExtractExecutableIconAsync(
        Stream source, CancellationToken cancellationToken = default)
    {
        await foreach (var icon in ExtractExecutableIconsAsync(source, cancellationToken).ConfigureAwait(false))
        {
            return icon;
        }

        return null;
    }

    /// <summary>Enumerates icon groups from a readable, seekable stream without taking ownership of it.</summary>
    public static IAsyncEnumerable<ResolvedIcon> ExtractExecutableIconsAsync(
        Stream source, CancellationToken cancellationToken = default) =>
        ExtractFromStream(source, cancellationToken);

    /// <summary>Lazily extracts bounded single-frame ICOs from a readable, seekable stream.</summary>
    /// <remarks>The caller owns the stream. Its original position is preserved after every read.</remarks>
    public static IAsyncEnumerable<ResolvedIcon> ExtractExecutableIconFramesAsync(
        Stream source, int maximumResourceBytes, int maximumFrameReads,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumResourceBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumFrameReads);
        return ExtractFromStream(source, cancellationToken, maximumResourceBytes, maximumFrameReads);
    }

    private static readonly HttpClient DefaultExecutableHttpClient = new(new HttpClientHandler { UseCookies = false });

    /// <summary>Extracts the first usable icon group from an HTTP URL using a shared client.</summary>
    public static Task<ResolvedIcon?> ExtractExecutableIconAsync(
        Uri address, CancellationToken cancellationToken = default) =>
        ExtractExecutableIconAsync(DefaultExecutableHttpClient, address, cancellationToken);

    /// <summary>Extracts the first usable icon group from an HTTP URL using byte ranges.</summary>
    /// <remarks>The caller owns the client, including its redirect and authentication policy.</remarks>
    public static async Task<ResolvedIcon?> ExtractExecutableIconAsync(
        HttpClient client, Uri address, CancellationToken cancellationToken = default)
    {
        await foreach (var icon in ExtractFromHttpAsync(client, address, cancellationToken).ConfigureAwait(false))
        {
            return icon;
        }

        return null;
    }

    /// <summary>Extracts icon frames over HTTP byte ranges and rejects full-file responses.</summary>
    /// <remarks>The caller owns the client, including its redirect and authentication policy.</remarks>
    public static IAsyncEnumerable<ResolvedIcon> ExtractExecutableIconFramesAsync(
        HttpClient client, Uri address, int maximumResourceBytes, int maximumFrameReads,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumResourceBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumFrameReads);
        return ExtractFromHttpAsync(client, address, cancellationToken, maximumResourceBytes, maximumFrameReads);
    }

    private static async IAsyncEnumerable<ResolvedIcon> ExtractFromHttpAsync(
        HttpClient client, Uri address, [EnumeratorCancellation] CancellationToken cancellationToken,
        int maximumResourceBytes = int.MaxValue, int? maximumFrameReads = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(address);
        using var guardedClient = new HttpClient(new ExecutableHttpRangeHandler(client));
        using var cache = new MemoryStream();
        using var source = await Espresso3389.HttpStream.HttpStream.CreateAsync(
            address, cache, false, 4096, null, guardedClient, cancellationToken).ConfigureAwait(false);
        await foreach (var icon in ExtractFromStream(
            source, cancellationToken, maximumResourceBytes, maximumFrameReads).ConfigureAwait(false))
        {
            yield return icon;
        }
    }

    private static IAsyncEnumerable<ResolvedIcon> ExtractFromStream(Stream source, CancellationToken cancellationToken,
        int maximumResourceBytes = int.MaxValue, int? maximumFrameReads = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead || !source.CanSeek)
        {
            throw new NotSupportedException("Executable icon extraction requires a readable, seekable stream.");
        }

        return ExtractExecutableIconsCoreAsync(source.Length, async (offset, buffer, token) =>
        {
            var position = source.Position;
            try
            {
                source.Position = offset;
                await source.ReadExactlyAsync(buffer, token).ConfigureAwait(false);
            }
            finally
            {
                source.Position = position;
            }
        }, cancellationToken, maximumResourceBytes, maximumFrameReads);
    }

    /// <summary>Extracts the first usable icon group as an ICO file from a bounded Windows PE source.</summary>
    public static async Task<ResolvedIcon?> ExtractExecutableIconAsync(
        long length, Func<long, int, Stream> openRange, CancellationToken cancellationToken = default)
    {
        await foreach (var icon in ExtractExecutableIconsAsync(length, openRange, cancellationToken).ConfigureAwait(false))
        {
            return icon;
        }

        return null;
    }

    /// <summary>Enumerates usable embedded icon groups as ICO files from a bounded Windows PE source.</summary>
    /// <remarks>The callback opens a readable stream at the requested offset. The resolver disposes each stream.</remarks>
    public static IAsyncEnumerable<ResolvedIcon> ExtractExecutableIconsAsync(
        long length, Func<long, int, Stream> openRange, CancellationToken cancellationToken = default)
        => ExtractFromRanges(length, openRange, cancellationToken);

    /// <summary>
    /// Lazily extracts single-frame ICOs from a bounded Windows PE source. Groups retain resource order, and
    /// frames within a group are ordered by descending declared area and then bit depth.
    /// </summary>
    /// <remarks>
    /// The byte limit applies to individual group directories and frame payloads, and excludes PE structural
    /// reads and synthesized ICO headers. The frame limit counts attempted payload reads across all groups,
    /// including malformed payloads. Oversized or missing resources do not consume a frame attempt.
    /// Each stream returned by <paramref name="openRange"/> is disposed by the resolver.
    /// </remarks>
    public static IAsyncEnumerable<ResolvedIcon> ExtractExecutableIconFramesAsync(
        long length, Func<long, int, Stream> openRange, int maximumResourceBytes, int maximumFrameReads,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumResourceBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumFrameReads);
        return ExtractFromRanges(length, openRange, cancellationToken, maximumResourceBytes, maximumFrameReads);
    }

    private static IAsyncEnumerable<ResolvedIcon> ExtractFromRanges(
        long length, Func<long, int, Stream> openRange, CancellationToken cancellationToken,
        int maximumResourceBytes = int.MaxValue, int? maximumFrameReads = null)
    {
        ArgumentNullException.ThrowIfNull(openRange);
        return ExtractExecutableIconsCoreAsync(length, async (offset, buffer, token) =>
        {
            using var range = openRange(offset, buffer.Length);
            await range.ReadExactlyAsync(buffer, token).ConfigureAwait(false);
        }, cancellationToken, maximumResourceBytes, maximumFrameReads);
    }

    private static async IAsyncEnumerable<ResolvedIcon> ExtractExecutableIconsCoreAsync(
        long length,
        Func<long, Memory<byte>, CancellationToken, ValueTask> readRange,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        int maximumResourceBytes = int.MaxValue, int? maximumFrameReads = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        cancellationToken.ThrowIfCancellationRequested();

        const long maximumLength = 64L * 1024 * 1024;
        if (length > maximumLength)
        {
            yield break;
        }

        var source = new ExecutableSource(readRange, length);
        ExecutableResources resources;
        try
        {
            var image = await ExecutableImage.ReadAsync(source, cancellationToken).ConfigureAwait(false);
            if (!image.IsPortableExecutable || !image.HasResources)
            {
                yield break;
            }

            resources = await ExecutableResources.ReadAsync(image, source, cancellationToken).ConfigureAwait(false);
        }
        catch (ExecutableReadException)
        {
            yield break;
        }

        await foreach (var icon in ExecutableIconExtractor.ExtractAllAsync(
            source, resources, cancellationToken, maximumResourceBytes, maximumFrameReads)
            .ConfigureAwait(false))
        {
            yield return new ResolvedIcon(IconFileFormat.Ico, icon);
        }
    }

    private static ResolvedIcon? ResolveDesktopExtension(string extension, int pixelSize)
    {
        if (extension.Length == 0)
        {
            return null;
        }

        return Volatile.Read(ref extensionIcons)
            .GetOrAdd((extension, pixelSize), static key =>
                new Lazy<ResolvedIcon?>(() => ResolveExtensionUncached(key.Extension, key.PixelSize)))
            .Value;
    }

    /// <summary>Refreshes subsequent extension lookups while existing images stay usable.</summary>
    public static void ClearCache()
    {
        LinuxFreeDesktopIconProvider.Instance.ClearMimeCache();
        Interlocked.Exchange(ref extensionIcons, new());
    }

    private static IFileExtensionIconProvider? SelectDesktopProvider()
    {
        if (OperatingSystem.IsLinux())
        {
            return LinuxFreeDesktopIconProvider.Instance;
        }

        if (OperatingSystem.IsWindows())
        {
            return WindowsShellIconProvider.Instance;
        }

        if (OperatingSystem.IsMacOS())
        {
            return MacDesktopIconProvider.Instance;
        }

        return null;
    }

    private static ResolvedIcon? ResolveExtensionUncached(string extension, int pixelSize)
    {
        try
        {
            return DesktopProvider?.ResolveExtensionIcon(extension, pixelSize);
        }
        catch
        {
            // Fall back gracefully if desktop icon lookup fails.
            return null;
        }
    }

    /// <summary>Returns the Windows Shell icon for an existing path, when available.</summary>
    public static ResolvedIcon? ResolveWindowsPath(string path, int pixelSize = 16)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pixelSize, 256);
        return WindowsShellIconProvider.Instance.ResolvePathIcon(path, pixelSize);
    }
}
