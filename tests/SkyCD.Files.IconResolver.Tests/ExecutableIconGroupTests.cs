using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Files.IconResolver.Parsing;
using Xunit;

namespace SkyCD.Files.IconResolver.Tests;

public sealed class ExecutableIconGroupTests
{
    [Fact]
    public async Task EnumeratesGroupsAndPreservesOriginalFrameBytes()
    {
        using var buffer = new MemoryStream();
        var small = Frame(16, 0x11);
        var large = Frame(32, 0x22);
        var second = Frame(24, 0x33);

        ExecutableResource Add(int type, int id, byte[] payload)
        {
            var offset = buffer.Position;
            buffer.Write(payload);
            return new ExecutableResource(type, id, 0, offset, payload.Length);
        }

        var resources = new ExecutableResources(
            [Add(14, 1, Group((10, 16), (20, 32))), Add(14, 2, Group((30, 24)))],
            [Add(3, 10, small), Add(3, 20, large), Add(3, 30, second)]);
        var bytes = buffer.ToArray();
        var source = new ExecutableSource((offset, output, _) =>
        {
            bytes.AsMemory((int)offset, output.Length).CopyTo(output);
            return ValueTask.CompletedTask;
        }, bytes.Length);

        var icons = new List<byte[]>();
        await foreach (var icon in ExecutableIconExtractor.ExtractAllAsync(source, resources, CancellationToken.None))
        {
            icons.Add(icon);
        }

        Assert.Equal(2, icons.Count);
        Assert.Equal(2, BinaryPrimitives.ReadUInt16LittleEndian(icons[0].AsSpan(4)));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(icons[1].AsSpan(4)));
        Assert.Equal(small, ReadFrame(icons[0], 0));
        Assert.Equal(large, ReadFrame(icons[0], 1));
        Assert.Equal(second, ReadFrame(icons[1], 0));
    }

    [Theory]
    [InlineData(40, 1, false)]
    [InlineData(40, 2, true)]
    [InlineData(39, 2, false)]
    public async Task BoundedFramesLimitPayloadReadsAndCountMalformedAttempts(
        int maximumBytes, int maximumReads, bool findsFrame)
    {
        using var buffer = new MemoryStream();
        ExecutableResource Add(int type, int id, byte[] payload)
        {
            var offset = buffer.Position;
            buffer.Write(payload);
            return new ExecutableResource(type, id, 0, offset, payload.Length);
        }

        // The large frame is declared second but tested first. Its payload is malformed.
        var directory = Add(14, 1, Group((10, 16), (20, 32)));
        var oversizedDirectory = Add(14, 2, new byte[41]);
        var small = Add(3, 10, Frame(16, 0x11));
        var large = Add(3, 20, new byte[40]);
        var resources = new ExecutableResources([oversizedDirectory, directory], [small, large]);
        var bytes = buffer.ToArray();
        var offsets = new List<long>();
        var source = new ExecutableSource((offset, output, _) =>
        {
            offsets.Add(offset);
            bytes.AsMemory((int)offset, output.Length).CopyTo(output);
            return ValueTask.CompletedTask;
        }, bytes.Length);

        var frames = new List<byte[]>();
        await foreach (var frame in ExecutableIconExtractor.ExtractAllAsync(
            source, resources, CancellationToken.None, maximumBytes, maximumReads))
        {
            frames.Add(frame);
        }

        if (findsFrame)
        {
            Assert.Equal(new[] { directory.DataOffset, large.DataOffset, small.DataOffset }, offsets);
            Assert.Equal(Frame(16, 0x11), ReadFrame(Assert.Single(frames), 0));
        }
        else
        {
            Assert.Empty(frames);
            Assert.Equal(maximumBytes < 40
                ? new[] { directory.DataOffset }
                : new[] { directory.DataOffset, large.DataOffset }, offsets);
        }
    }

    [Fact]
    public async Task BoundedFramesReadOnlyThePreferredFrameWhenEnumerationStops()
    {
        var directory = Group((10, 16), (20, 32));
        var small = Frame(16, 0x11);
        var large = Frame(32, 0x22);
        byte[] bytes = [.. directory, .. small, .. large];
        var resources = new ExecutableResources(
            [new ExecutableResource(14, 1, 0, 0, directory.Length)],
            [new ExecutableResource(3, 10, 0, directory.Length, small.Length),
             new ExecutableResource(3, 20, 0, directory.Length + small.Length, large.Length)]);
        var offsets = new List<long>();
        var source = new ExecutableSource((offset, output, _) =>
        {
            offsets.Add(offset);
            bytes.AsMemory((int)offset, output.Length).CopyTo(output);
            return ValueTask.CompletedTask;
        }, bytes.Length);

        await using var frames = ExecutableIconExtractor.ExtractAllAsync(
            source, resources, CancellationToken.None, 40, 2).GetAsyncEnumerator();
        Assert.True(await frames.MoveNextAsync());
        Assert.Equal(large, ReadFrame(frames.Current, 0));
        Assert.Equal(new long[] { 0, directory.Length + small.Length }, offsets);
    }

    private static byte[] Frame(byte size, byte marker)
    {
        var dib = new byte[40];
        dib[0] = 40;
        dib[4] = size;
        dib[8] = (byte)(size * 2);
        dib[^1] = marker;
        return dib;
    }

    private static byte[] Group(params (ushort Id, byte Size)[] frames)
    {
        var data = new byte[6 + frames.Length * 14];
        data[2] = 1;
        data[4] = (byte)frames.Length;
        for (var index = 0; index < frames.Length; index++)
        {
            var entry = data.AsSpan(6 + index * 14, 14);
            entry[0] = entry[1] = frames[index].Size;
            entry[8] = 40;
            BinaryPrimitives.WriteUInt16LittleEndian(entry[12..], frames[index].Id);
        }

        return data;
    }

    private static byte[] ReadFrame(byte[] ico, int index)
    {
        var entry = ico.AsSpan(6 + index * 16);
        var length = BinaryPrimitives.ReadInt32LittleEndian(entry[8..]);
        var offset = BinaryPrimitives.ReadInt32LittleEndian(entry[12..]);
        return ico.AsSpan(offset, length).ToArray();
    }
}
