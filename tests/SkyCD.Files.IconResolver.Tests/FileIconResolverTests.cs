using System.IO;
using System.Threading.Tasks;
using SkiaSharp;
using Xunit;

namespace SkyCD.Files.IconResolver.Tests;

public sealed class FileIconResolverTests
{
    [Fact]
    public void ResolveFallback_ReturnsPngAtRequestedSize()
    {
        var png = FileIconResolver.ResolveFallback(".PDF", 24);
        Assert.NotNull(png);
        Assert.Equal(IconFileFormat.Png, png.Format);

        using var bitmap = SKBitmap.Decode(png.Data.ToArray());
        Assert.NotNull(bitmap);
        Assert.Equal(24, bitmap.Width);
        Assert.Equal(24, bitmap.Height);
    }

    [Fact]
    public async Task ExtractExecutableIconAsync_ReturnsNullForNonExecutable()
    {
        var data = new byte[128];
        var png = await FileIconResolver.ExtractExecutableIconAsync(data.Length,
            (offset, length) => new MemoryStream(data, (int)offset, length, writable: false));

        Assert.Null(png);
    }
}
