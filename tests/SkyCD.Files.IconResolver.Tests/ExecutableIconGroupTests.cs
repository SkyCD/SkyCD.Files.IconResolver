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
