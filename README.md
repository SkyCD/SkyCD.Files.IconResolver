# SkyCD.Files.IconResolver

A .NET 10 library for file-type icons and icons embedded in Windows PE files. Results expose their encoded bytes and an `IconFileFormat` value. Desktop icons preserve the image data supplied by the system. Linux returns the original theme file, Windows serializes the shell icon as ICO, and macOS returns the TIFF representation from AppKit. Embedded Windows executable icons are extracted as ICO data.

```csharp
using SkyCD.Files.IconResolver;

ResolvedIcon? pdf = FileIconResolver.ResolveExtension(".pdf", 32);
ResolvedIcon? defaultIcon = await FileIconResolver.ExtractExecutableIconAsync("example.exe");
await foreach (ResolvedIcon icon in FileIconResolver.ExtractExecutableIconsAsync("example.exe"))
{
    Console.WriteLine($"{icon.Format}: {icon.Data.Length} bytes");
}
```

File-type lookup uses desktop associations where available and returns null when none can be resolved. The requested size is a selection hint. Check `ResolvedIcon.Format` before decoding the data. For example, a macOS desktop lookup returns `IconFileFormat.Tiff`, while the Windows PE extraction methods return `IconFileFormat.Ico`. The returned extension data is shared. Call `ClearCache` after desktop association or theme changes.

PE icon extraction reads the file without running it and works on Windows, Linux, and macOS. Unsupported files, files over 64 MiB, and files without usable icons yield no results. The range-reader overload supports callers that provide their own bounded streams. The iterator yields one ICO per usable PE icon group in resource order, preserving its original PNG or DIB frames up to 4 MiB per group. The singular method returns the first usable group. Consumers can use SkyCD.Media.Imaging for image conversion and rendering.

The PE reader and decoder are adapted from [SkyCD.Plugin.Metadata.Executable](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Executable/tree/202e4079653c61cfc99301704713b668b18f5bb8), copyright © 2026 SkyCD contributors, under the MIT license.
