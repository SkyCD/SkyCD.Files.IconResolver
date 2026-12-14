using System;
using System.IO;
using System.Threading.Tasks;
using SkyCD.Files.IconResolver;
using Xunit;

namespace SkyCD.Files.IconResolver.Tests;

public sealed class FileIconResolverTests
{
    [Fact]
    public void ResolveDesktopIcon_ReturnsOriginalSvgData()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var icons = Path.Combine(root, "Example", "scalable", "mimetypes");
        Directory.CreateDirectory(icons);
        try
        {
            var svg = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 16 16'><rect width='16' height='16'/></svg>"u8.ToArray();
            File.WriteAllBytes(Path.Combine(icons, "application-pdf.svg"), svg);
            var provider = new LinuxFreeDesktopIconProvider
            {
                ForceEnable = true,
                ExplicitThemeName = "Example",
                SearchDirectories = [root],
                ApplicationIconNames = _ => []
            };

            var icon = provider.ResolveExtensionIcon(".pdf", 48);
            Assert.NotNull(icon);
            Assert.Equal(IconFileFormat.Svg, icon.Format);
            Assert.Equal(svg, icon.Data.ToArray());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExtractExecutableIconAsync_ReturnsNullForNonExecutable()
    {
        var data = new byte[128];
        var icon = await FileIconResolver.ExtractExecutableIconAsync(data.Length,
            (offset, length) => new MemoryStream(data, (int)offset, length, writable: false));

        Assert.Null(icon);
    }
}
