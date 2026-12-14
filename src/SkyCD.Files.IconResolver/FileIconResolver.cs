using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using SkyCD.Files.IconResolver.Exceptions;
using SkyCD.Files.IconResolver.Models;
using SkyCD.Files.IconResolver.Parsing;

namespace SkyCD.Files.IconResolver;

/// <summary>Resolves desktop file icons and supplies portable icons when a desktop icon is unavailable.</summary>
public static class FileIconResolver
{
    private static ConcurrentDictionary<(string Extension, int PixelSize), Lazy<byte[]?>> extensionIcons = new();

    /// <summary>Returns a PNG for a desktop file type, using a built-in fallback when needed.</summary>
    /// <remarks>The returned bytes are shared. The requested size is a preference for desktop icons.</remarks>
    public static ResolvedIcon? ResolveExtension(string? extension, int pixelSize = 16)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pixelSize, 256);
        return ResolveExtensionBytes(extension, pixelSize) is { } png ? new ResolvedIcon(IconFileFormat.Png, png) : null;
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

    /// <summary>Extracts the first usable icon group from a bounded Windows PE source.</summary>
    public static async Task<ResolvedIcon?> ExtractExecutableIconAsync(
        long length, Func<long, int, Stream> openRange, CancellationToken cancellationToken = default)
    {
        await foreach (var icon in ExtractExecutableIconsAsync(length, openRange, cancellationToken).ConfigureAwait(false))
        {
            return icon;
        }

        return null;
    }

    /// <summary>Enumerates usable embedded icon groups from a bounded Windows PE source.</summary>
    /// <remarks>The callback opens a readable stream at the requested offset. The resolver disposes each stream.</remarks>
    public static IAsyncEnumerable<ResolvedIcon> ExtractExecutableIconsAsync(
        long length, Func<long, int, Stream> openRange, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(openRange);
        return ExtractExecutableIconsCoreAsync(length, async (offset, buffer, token) =>
        {
            using var range = openRange(offset, buffer.Length);
            await range.ReadExactlyAsync(buffer, token).ConfigureAwait(false);
        }, cancellationToken);
    }

    private static async IAsyncEnumerable<ResolvedIcon> ExtractExecutableIconsCoreAsync(
        long length,
        Func<long, Memory<byte>, CancellationToken, ValueTask> readRange,
        [EnumeratorCancellation] CancellationToken cancellationToken)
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

        await foreach (var icon in ExecutableIconExtractor.ExtractAllAsync(source, resources, cancellationToken)
            .ConfigureAwait(false))
        {
            yield return new ResolvedIcon(IconFileFormat.Ico, icon);
        }
    }

    private static byte[]? ResolveExtensionBytes(string? extension, int pixelSize = 16)
    {
        var normalized = NormalizeExtension(extension);
        return Volatile.Read(ref extensionIcons)
            .GetOrAdd((normalized, pixelSize), static key =>
                new Lazy<byte[]?>(() => ResolveExtensionUncached(key.Extension, key.PixelSize)))
            .Value;
    }

    /// <summary>Refreshes subsequent extension lookups while existing images stay usable.</summary>
    public static void ClearCache()
    {
        LinuxFreeDesktopIconProvider.Instance.ClearMimeCache();
        Interlocked.Exchange(ref extensionIcons, new());
    }

    internal static string NormalizeExtension(string? extension)
    {
        var normalized = (extension ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant();
        return normalized.AsSpan().ContainsAny('/', '\\', '\0') ? string.Empty : normalized;
    }

    private static byte[]? ResolveExtensionUncached(string extension, int pixelSize)
    {
        IFileExtensionIconProvider? desktopProvider = null;
        if (LinuxFreeDesktopIconProvider.Instance.IsEnabled)
        {
            desktopProvider = LinuxFreeDesktopIconProvider.Instance;
        }
        else if (OperatingSystem.IsWindows())
        {
            desktopProvider = WindowsShellIconProvider.Instance;
        }
        else if (OperatingSystem.IsMacOS())
        {
            desktopProvider = MacDesktopIconProvider.Instance;
        }

        try
        {
            if (desktopProvider?.ResolveExtensionIcon(extension, pixelSize) is { } desktopIcon)
            {
                return desktopIcon;
            }
        }
        catch
        {
            // Fall back gracefully if desktop icon lookup fails.
        }

        return PortableExtensionIconProvider.Instance.ResolveExtensionIcon(extension, pixelSize);
    }

    /// <summary>Returns the Windows Shell icon for an existing path, when available.</summary>
    public static ResolvedIcon? ResolveWindowsPath(string path, int pixelSize = 16)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pixelSize, 256);
        var png = WindowsShellIconProvider.Instance.ResolvePathIcon(path, pixelSize);
        return png is null ? null : new ResolvedIcon(IconFileFormat.Png, png);
    }

    /// <summary>Returns built-in PNG artwork for a file type without consulting the desktop.</summary>
    public static ResolvedIcon? ResolveFallback(string? extension, int pixelSize = 16)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pixelSize, 256);
        var png = PortableExtensionIconProvider.Instance.ResolveExtensionIcon(NormalizeExtension(extension), pixelSize);
        return png is null ? null : new ResolvedIcon(IconFileFormat.Png, png);
    }
}
