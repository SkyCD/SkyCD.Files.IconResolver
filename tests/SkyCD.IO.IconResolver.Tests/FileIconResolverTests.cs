using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using System.Threading.Tasks;
using Xunit;

namespace SkyCD.IO.IconResolver.Tests;

public sealed class FileIconResolverTests
{
    [Fact]
    public void ResolveExtension_UsesNativeIconOrSharesOneGenericFallback()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var icons = Path.Combine(root, "Example", "scalable", "mimetypes");
        Directory.CreateDirectory(icons);
        var provider = LinuxFreeDesktopIconProvider.Instance;
        var originalProvider = FileIconResolver.DesktopProvider;
        try
        {
            provider.ForceEnable = true;
            FileIconResolver.DesktopProvider = provider;
            provider.ExplicitThemeName = "Example";
            provider.SearchDirectories = [root];
            provider.ApplicationIconNames = _ => [];
            FileIconResolver.ClearCache();

            var nativeBytes = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 16 16'><rect width='16' height='16'/></svg>"u8.ToArray();
            File.WriteAllBytes(Path.Combine(icons, "application-pdf.svg"), nativeBytes);
            var native = FileIconResolver.ResolveExtension(".PDF", 48);
            Assert.Equal(nativeBytes, native.Data.ToArray());

            var generic = FileIconResolver.GenericFileIcon;
            Assert.Equal(IconFileFormat.Svg, generic.Format);
            var svg = XElement.Parse(Encoding.UTF8.GetString(generic.Data.Span));
            Assert.Equal(XName.Get("svg", "http://www.w3.org/2000/svg"), svg.Name);
            Assert.Same(generic, FileIconResolver.ResolveExtension("zip", 16));
            Assert.Same(generic, FileIconResolver.ResolveExtension("unassociated-test", 32));
            Assert.Same(generic, FileIconResolver.ResolveExtension(null));
            Assert.Same(generic, FileIconResolver.ResolveExtension("path/to/file"));
        }
        finally
        {
            provider.ForceEnable = false;
            provider.ExplicitThemeName = null;
            provider.SearchDirectories = null;
            provider.ApplicationIconNames = LinuxDesktopAssociation.GetIconNames;
            FileIconResolver.DesktopProvider = originalProvider;
            FileIconResolver.ClearCache();
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(".svg", IconFileFormat.Svg)]
    [InlineData(".tif", IconFileFormat.Tiff)]
    [InlineData(".tiff", IconFileFormat.Tiff)]
    public void ResolveDesktopIcon_ReturnsOriginalDataAndFormat(string extension, IconFileFormat format)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var icons = Path.Combine(root, "Example", "scalable", "mimetypes");
        Directory.CreateDirectory(icons);
        try
        {
            var bytes = format == IconFileFormat.Svg
                ? "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 16 16'><rect width='16' height='16'/></svg>"u8.ToArray()
                : new byte[] { 0x49, 0x49, 42, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            File.WriteAllBytes(Path.Combine(icons, "application-pdf" + extension), bytes);
            var provider = new LinuxFreeDesktopIconProvider
            {
                ForceEnable = true,
                ExplicitThemeName = "Example",
                SearchDirectories = [root],
                ApplicationIconNames = _ => []
            };

            var icon = provider.ResolveExtensionIcon(".pdf", 48);
            Assert.NotNull(icon);
            Assert.Equal(format, icon.Format);
            Assert.Equal(bytes, icon.Data.ToArray());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ResolveExtension_ReturnsNativeTiffOnMacOS()
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(12))
        {
            return;
        }

        Assert.True(NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/Versions/C/AppKit", out var appKit),
            "AppKit must be loadable on macOS.");
        Assert.True(NativeLibrary.TryLoad("/System/Library/Frameworks/UniformTypeIdentifiers.framework/Versions/A/UniformTypeIdentifiers", out var uniformTypes),
            "UniformTypeIdentifiers must be loadable on macOS.");
        NativeLibrary.Free(appKit);
        NativeLibrary.Free(uniformTypes);

        var icon = MacDesktopIconProvider.Instance.ResolveExtensionIcon("txt", 32);
        Assert.NotNull(icon);
        Assert.Equal(IconFileFormat.Tiff, icon.Format);
        Assert.False(icon.Data.IsEmpty);
    }

    [Fact]
    public async Task ExtractExecutableIconAsync_ReturnsNullForNonExecutable()
    {
        var data = new byte[128];
        var icon = await FileIconResolver.ExtractExecutableIconAsync(data.Length,
            (offset, length) => new MemoryStream(data, (int)offset, length, writable: false));

        Assert.Null(icon);
    }
    [Fact]
    public async Task ExtractExecutableIconAsync_PreservesTheCallerOwnedStreamPosition()
    {
        using var source = new MemoryStream(new byte[128]);
        source.Position = 37;
        Assert.Null(await FileIconResolver.ExtractExecutableIconAsync(source));
        Assert.Equal(37, source.Position);
        Assert.True(source.CanRead);
        await foreach (var frame in FileIconResolver.ExtractExecutableIconFramesAsync(source, 4096, 1))
        {
            Assert.Fail("A non-executable stream must not contain icon frames.");
        }
        Assert.Equal(37, source.Position);
        Assert.True(source.CanSeek);
    }
}
