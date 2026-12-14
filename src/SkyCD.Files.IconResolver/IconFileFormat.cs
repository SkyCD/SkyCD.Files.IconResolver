namespace SkyCD.Files.IconResolver;

/// <summary>The file format of an icon's encoded data.</summary>
public enum IconFileFormat
{
    /// <summary>Portable Network Graphics.</summary>
    Png,
    /// <summary>Windows icon container, including extracted PE icon groups.</summary>
    Ico,
    /// <summary>Windows bitmap.</summary>
    Bmp,
    /// <summary>JPEG image.</summary>
    Jpeg,
    /// <summary>Scalable Vector Graphics.</summary>
    Svg,
    /// <summary>TIFF image data, including the native macOS AppKit icon representation.</summary>
    Tiff,
    /// <summary>X PixMap image.</summary>
    Xpm,
    /// <summary>WebP image.</summary>
    WebP
}
