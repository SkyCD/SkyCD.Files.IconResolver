using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Files.IconResolver.Exceptions;

namespace SkyCD.Files.IconResolver.Parsing;

internal static class ExecutableIconExtractor
{
    private const int HeaderSize = 6;
    private const int GroupEntrySize = 14;
    private const int IconEntrySize = 16;
    private const int MaximumGroupEntries = 256;
    private const int MaximumIconBytes = 4 * 1024 * 1024;
    public static async IAsyncEnumerable<byte[]> ExtractAllAsync(
        ExecutableSource source, ExecutableResources resources,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        int maximumResourceBytes = int.MaxValue, int? maximumFrameReads = null)
    {
        var icons = new Dictionary<(int Id, int Language), ExecutableResource>();
        var firstById = new Dictionary<int, ExecutableResource>();
        foreach (var icon in resources.Icons)
        {
            icons.TryAdd((icon.Name, icon.Language), icon);
            firstById.TryAdd(icon.Name, icon);
        }

        var frameReads = 0;
        foreach (var group in resources.IconGroups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (group.Length > Math.Min(maximumResourceBytes, HeaderSize + GroupEntrySize * MaximumGroupEntries))
            {
                continue;
            }

            var directory = await TryReadAsync(source, group, cancellationToken).ConfigureAwait(false);
            if (directory is null)
            {
                continue;
            }

            var frames = new List<(int EntryOffset, byte[] Payload)>();
            var totalBytes = 0;
            IEnumerable<IconCandidate> candidates = ReadCandidates(directory);
            if (maximumFrameReads.HasValue)
            {
                candidates = candidates.OrderByDescending(candidate => candidate.Area)
                    .ThenByDescending(candidate => candidate.BitDepth);
            }

            foreach (var candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!icons.TryGetValue((candidate.ResourceId, group.Language), out var resource) &&
                    !firstById.TryGetValue(candidate.ResourceId, out resource))
                {
                    continue;
                }

                if (resource.Length != candidate.Length || resource.Length > Math.Min(maximumResourceBytes, MaximumIconBytes - totalBytes))
                {
                    continue;
                }

                frameReads++;
                var payload = await TryReadAsync(source, resource, cancellationToken).ConfigureAwait(false);
                if (payload is not null && HasIconPayloadHeader(payload))
                {
                    if (maximumFrameReads.HasValue)
                    {
                        yield return PackIcon(directory, [(candidate.Offset, payload)], payload.Length);
                    }
                    else
                    {
                        frames.Add((candidate.Offset, payload));
                        totalBytes += payload.Length;
                    }
                }

                if (frameReads == maximumFrameReads)
                {
                    yield break;
                }
            }

            if (frames.Count > 0)
            {
                yield return PackIcon(directory, frames, totalBytes);
            }
        }
    }

    private static List<IconCandidate> ReadCandidates(ReadOnlySpan<byte> directory)
    {
        var candidates = new List<IconCandidate>();
        if (directory.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(directory) != 0x0001_0000)
        {
            return candidates;
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(directory[4..]);
        if (count > MaximumGroupEntries || directory.Length < HeaderSize + count * GroupEntrySize)
        {
            return candidates;
        }

        for (var index = 0; index < count; index++)
        {
            var offset = HeaderSize + index * GroupEntrySize;
            var entry = directory[offset..];
            candidates.Add(new IconCandidate(
                offset,
                BinaryPrimitives.ReadUInt16LittleEndian(entry[12..]),
                BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]),
                (entry[0] == 0 ? 256 : entry[0]) * (entry[1] == 0 ? 256 : entry[1]),
                BinaryPrimitives.ReadUInt16LittleEndian(entry[6..])));
        }

        return candidates;
    }

    private static async Task<byte[]?> TryReadAsync(
        ExecutableSource source, ExecutableResource resource, CancellationToken cancellationToken)
    {
        try
        {
            return await source.ReadAsync(resource.DataOffset, resource.Length, cancellationToken).ConfigureAwait(false);
        }
        catch (ExecutableReadException)
        {
            return null;
        }
    }

    private static bool HasIconPayloadHeader(ReadOnlySpan<byte> payload)
    {
        ReadOnlySpan<byte> pngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
        return (payload.Length >= 33 && payload.StartsWith(pngSignature)) ||
            (payload.Length >= 40 && BinaryPrimitives.ReadUInt32LittleEndian(payload) is 40 or 52 or 56 or 108 or 124);
    }

    private static byte[] PackIcon(
        ReadOnlySpan<byte> directory, IReadOnlyList<(int EntryOffset, byte[] Payload)> frames, int totalBytes)
    {
        var payloadOffset = HeaderSize + IconEntrySize * frames.Count;
        var ico = new byte[payloadOffset + totalBytes];
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(4), (ushort)frames.Count);

        for (var index = 0; index < frames.Count; index++)
        {
            var (entryOffset, payload) = frames[index];
            var entry = ico.AsSpan(HeaderSize + index * IconEntrySize, IconEntrySize);
            directory.Slice(entryOffset, 8).CopyTo(entry);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], (uint)payload.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[12..], (uint)payloadOffset);
            payload.CopyTo(ico.AsSpan(payloadOffset));
            payloadOffset += payload.Length;
        }

        return ico;
    }

    private readonly record struct IconCandidate(int Offset, int ResourceId, uint Length, int Area, int BitDepth);
}
