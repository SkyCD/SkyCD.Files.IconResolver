using System;
using System.Runtime.InteropServices;

namespace SkyCD.IO.IconResolver;

internal sealed class MacDesktopIconProvider : IFileExtensionIconProvider
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private const string AppKit = "/System/Library/Frameworks/AppKit.framework/Versions/C/AppKit";
    private const string UniformTypeIdentifiers =
        "/System/Library/Frameworks/UniformTypeIdentifiers.framework/Versions/A/UniformTypeIdentifiers";
    private static readonly Lazy<bool> FrameworksLoaded = new(() =>
        NativeLibrary.TryLoad(AppKit, out _) && NativeLibrary.TryLoad(UniformTypeIdentifiers, out _));

    internal static MacDesktopIconProvider Instance { get; } = new();

    public ResolvedIcon? ResolveExtensionIcon(string extension, int pixelSize = 16)
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(12) || !FrameworksLoaded.Value)
        {
            return null;
        }

        var pool = objc_autoreleasePoolPush();
        try
        {
            var suffix = SendUtf8(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), extension);
            var contentType = Send(objc_getClass("UTType"), sel_registerName("typeWithFilenameExtension:"), suffix);
            var workspace = Send(objc_getClass("NSWorkspace"), sel_registerName("sharedWorkspace"));
            if (contentType == 0)
            {
                return ReadNativeIcon(Send(workspace, sel_registerName("iconForFileType:"), suffix));
            }

            var application = Send(workspace, sel_registerName("URLForApplicationToOpenContentType:"), contentType);
            if (application != 0)
            {
                var path = Send(application, sel_registerName("path"));
                var image = Send(workspace, sel_registerName("iconForFile:"), path);
                if (ReadNativeIcon(image) is { } icon)
                {
                    return icon;
                }
            }

            // File type icons remain available when Launch Services has no associated application.
            return ReadNativeIcon(Send(workspace, sel_registerName("iconForContentType:"), contentType))
                   ?? ReadNativeIcon(Send(workspace, sel_registerName("iconForFileType:"), suffix));
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    private static ResolvedIcon? ReadNativeIcon(nint image)
    {
        var tiff = Send(image, sel_registerName("TIFFRepresentation"));
        const int maxIconBytes = 16 * 1024 * 1024;
        var length = (long)Send(tiff, sel_registerName("length"));
        if (length > maxIconBytes)
        {
            // Multi-resolution system icons can exceed the limit in an uncompressed TIFF.
            const int tiffCompressionLzw = 5;
            tiff = SendTiff(image, sel_registerName("TIFFRepresentationUsingCompression:factor:"),
                tiffCompressionLzw, 1f);
            length = (long)Send(tiff, sel_registerName("length"));
        }

        if (length is <= 0 or > maxIconBytes)
        {
            return null;
        }

        var bytes = new byte[length];
        Marshal.Copy(Send(tiff, sel_registerName("bytes")), bytes, 0, bytes.Length);
        return new ResolvedIcon(IconFileFormat.Tiff, bytes);
    }

    [DllImport(ObjC)]
    private static extern nint objc_autoreleasePoolPush();

    [DllImport(ObjC)]
    private static extern void objc_autoreleasePoolPop(nint pool);

    [DllImport(ObjC)]
    private static extern nint objc_getClass(string name);

    [DllImport(ObjC)]
    private static extern nint sel_registerName(string name);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector, nint argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector, nint first, nint second);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint SendUtf8(nint receiver, nint selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint SendTiff(nint receiver, nint selector, nuint compression, float factor);
}
