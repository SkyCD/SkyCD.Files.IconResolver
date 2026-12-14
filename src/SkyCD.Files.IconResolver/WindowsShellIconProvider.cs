using System;
using Vanara.InteropServices;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Vanara.PInvoke;
using static Vanara.PInvoke.Shell32;
using static Vanara.PInvoke.ShlwApi;
using static Vanara.PInvoke.User32;

namespace SkyCD.Files.IconResolver;

internal sealed class WindowsShellIconProvider : IFileExtensionIconProvider
{
    private static readonly Lazy<(int? Unassociated, int? Associated)> GenericIconIndices =
        new(() => OperatingSystem.IsWindows()
            ? (GetStockIconIndex(SHSTOCKICONID.SIID_DOCNOASSOC), GetStockIconIndex(SHSTOCKICONID.SIID_DOCASSOC))
            : default);

    public static WindowsShellIconProvider Instance { get; } = new();

    public ResolvedIcon? ResolveExtensionIcon(string extension, int pixelSize = 16)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var normalized = (extension ?? string.Empty).Trim().TrimStart('.');
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        var fileExtension = "." + normalized;
        var application = GetAssociatedExecutable(fileExtension);
        if (application is not null && File.Exists(application))
        {
            var icon = ResolvePathIcon(application, pixelSize);
            if (icon is not null)
            {
                return icon;
            }
        }

        return GetShellIcon(fileExtension, isExtension: true, pixelSize);
    }

    public ResolvedIcon? ResolvePathIcon(string path, int pixelSize = 16)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        return GetShellIcon(path, isExtension: false, pixelSize);
    }

    [SupportedOSPlatform("windows")]
    private static string? GetAssociatedExecutable(string extension)
    {
        uint length = 0;
        if (AssocQueryString(ASSOCF.ASSOCF_NONE, ASSOCSTR.ASSOCSTR_EXECUTABLE, extension, null, null, ref length) != HRESULT.S_FALSE || length == 0)
        {
            return null;
        }

        var path = new StringBuilder((int)length);
        return AssocQueryString(ASSOCF.ASSOCF_NONE, ASSOCSTR.ASSOCSTR_EXECUTABLE, extension, null, path, ref length) == HRESULT.S_OK
            ? path.ToString()
            : null;
    }

    [SupportedOSPlatform("windows")]
    private static ResolvedIcon? GetShellIcon(string pathOrExt, bool isExtension, int pixelSize)
    {
        var psfi = new SHFILEINFO();
        var flags = SHGFI.SHGFI_ICON | (pixelSize <= 16 ? SHGFI.SHGFI_SMALLICON : SHGFI.SHGFI_LARGEICON);
        FileAttributes attrs = 0;

        if (isExtension)
        {
            flags |= SHGFI.SHGFI_USEFILEATTRIBUTES;
            attrs = FileAttributes.Normal;
        }

        var result = SHGetFileInfo(pathOrExt, attrs, ref psfi, Marshal.SizeOf<SHFILEINFO>(), flags);
        if (result == IntPtr.Zero || psfi.hIcon.IsNull)
        {
            return null;
        }

        try
        {
            if (isExtension)
            {
                var (unassociated, associated) = GenericIconIndices.Value;
                if (psfi.iIcon == unassociated || psfi.iIcon == associated)
                {
                    return null;
                }
            }

            return SerializeShellIcon(psfi.hIcon);
        }
        catch
        {
            return null;
        }
        finally
        {
            DestroyIcon(psfi.hIcon);
        }
    }

    [SupportedOSPlatform("windows")]
    private static int? GetStockIconIndex(SHSTOCKICONID stockIconId)
    {
        var info = SHSTOCKICONINFO.Default;
        return SHGetStockIconInfo(stockIconId, SHGSI.SHGSI_SYSICONINDEX, ref info).Succeeded
            ? info.iSysImageIndex
            : null;
    }

    [SupportedOSPlatform("windows")]
    private static ResolvedIcon? SerializeShellIcon(HICON icon)
    {
        var descriptor = new IconPictureDescription
        {
            Size = Marshal.SizeOf<IconPictureDescription>(),
            Type = Ole32.PICTYPE.PICTYPE_ICON,
            Icon = icon
        };
        var pictureId = typeof(Ole32.IPicture).GUID;
        if (OleCreatePictureIndirect(in descriptor, in pictureId, false, out var value).Failed ||
            value is not Ole32.IPicture picture)
        {
            return null;
        }

        try
        {
            using var buffer = new MemoryStream();
            using var stream = new ComStream(buffer, leaveOpen: true);
            return picture.SaveAsFile(stream, true, out var length).Succeeded && length > 0
                ? new ResolvedIcon(IconFileFormat.Ico, buffer.ToArray())
                : null;
        }
        finally
        {
            Marshal.ReleaseComObject(picture);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconPictureDescription
    {
        public int Size;
        public Ole32.PICTYPE Type;
        public HICON Icon;
        // The native PICTDESC union also holds a metafile handle with two extents.
        private int unusedExtentX;
        private int unusedExtentY;
    }

    [DllImport("oleaut32.dll", ExactSpelling = true)]
    private static extern HRESULT OleCreatePictureIndirect(
        in IconPictureDescription description, in Guid interfaceId,
        [MarshalAs(UnmanagedType.Bool)] bool ownsHandle,
        [MarshalAs(UnmanagedType.Interface)] out object? picture);
}
