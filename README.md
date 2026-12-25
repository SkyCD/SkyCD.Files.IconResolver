[![License](https://img.shields.io/badge/license-BSD--2--Clause%20%2B%20MIT-blue?style=flat-square&logo=opensourceinitiative&logoColor=white)](https://github.com/SkyCD/SkyCD.IO.IconResolver/blob/main/LICENSE)
[![Release](https://img.shields.io/github/v/tag/SkyCD/SkyCD.IO.IconResolver?style=flat-square&sort=semver&logo=github&logoColor=white&label=release&color=brightgreen)](https://github.com/SkyCD/SkyCD.IO.IconResolver/releases)
[![Build](https://img.shields.io/github/actions/workflow/status/SkyCD/SkyCD.IO.IconResolver/ci.yml?style=flat-square&branch=main&logo=github&logoColor=white&label=build)](https://github.com/SkyCD/SkyCD.IO.IconResolver/actions/workflows/ci.yml?branch=main)
[![NuGet downloads](https://img.shields.io/nuget/dt/SkyCD.IO.IconResolver?style=flat-square&logo=nuget&logoColor=white&label=NuGet%20downloads)](https://www.nuget.org/packages/SkyCD.IO.IconResolver)
[![.NET](https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FSkyCD%2FSkyCD.IO.IconResolver%2Fmain%2Fsrc%2FSkyCD.IO.IconResolver%2FSkyCD.IO.IconResolver.csproj&query=%2F%2FTargetFramework%5B1%5D&label=.NET&color=512BD4&logo=dotnet&logoColor=white)](https://learn.microsoft.com/en-us/dotnet/core/versions/)

# SkyCD.IO.IconResolver

This library decides which small picture stands next to a file. It asks the operating system what an extension means, through the icon theme on Linux, the file associations and shell on Windows, and the type database on macOS, and for Windows programs it opens the executable and takes the icon out of the file rather than running it. A caller on Windows, Linux or macOS gets the same shape of answer every time: a format name plus the encoded bytes, which it then decodes and draws itself. It does this without pulling a user-interface toolkit into the consuming project.

## Why this library?

- One assembly answers for three desktops. The provider is selected once for the current operating system, GIO is initialized only on the Linux path, and AppKit and UniformTypeIdentifiers are bound at first use on macOS, so unavailable desktop APIs can fall back to the generic file icon.
- The awkward part of each desktop call is handled here rather than in the caller. The shell returns an icon handle instead of bytes, so the provider serializes it to ICO and releases the handle, the macOS lookup wraps its Objective-C message sends in an autorelease pool, and a machine without GIO can use the generic file icon.
- A Windows program's icon is taken from its bytes, so the file is never loaded or run and the same read works on Linux and macOS, with the source length capped and a limit on how much one lookup may read.

## Installation

### From NuGet.org

The package is published to [NuGet.org](https://www.nuget.org/packages/SkyCD.IO.IconResolver) through Trusted Publishing.

```sh
dotnet add package SkyCD.IO.IconResolver --version 0.1.4
```

### From source

You need the current .NET SDK; the repository has no submodules, no native build step and no global.json. The project builds managed code only and ships no native assets of its own, but the Linux desktop path needs the GIO and GLib shared libraries at run time, and the macOS path needs the AppKit and UniformTypeIdentifiers frameworks.

```powershell
git clone https://github.com/SkyCD/SkyCD.IO.IconResolver
cd SkyCD.IO.IconResolver
dotnet restore SkyCD.IO.IconResolver.slnx --locked-mode
dotnet pack src/SkyCD.IO.IconResolver/SkyCD.IO.IconResolver.csproj -c Release -o artifacts
dotnet nuget add source ./artifacts --name skycd-local
```

The generic fallback is a single neutral blank-file SVG. It requires no icon library or UI toolkit.

## Usage

A desktop lookup takes an extension and returns the OS-supplied icon or the shared generic file icon. Extension normalization uses SkyCD.IO.FileSystem. An executable read takes a path or a caller-owned byte source.

```csharp
using SkyCD.IO.IconResolver;

ResolvedIcon icon = FileIconResolver.ResolveExtension(".pdf", 48);
Console.WriteLine($"{icon.Format} icon, {icon.Data.Length} bytes");
```

Read an executable's icon, or every icon group in it:

```csharp
ResolvedIcon? first = await FileIconResolver.ExtractExecutableIconAsync("example.exe");
Console.WriteLine(first is null ? "no usable icon" : $"{first.Format}, {first.Data.Length} bytes");
await foreach (ResolvedIcon group in FileIconResolver.ExtractExecutableIconsAsync("example.exe"))
{
    Console.WriteLine($"{group.Format}: {group.Data.Length} bytes");
}
```

Callers that already read the file, and that need to cap how many bytes this library may ask for, pass a length and a range callback. The resolver disposes every stream the callback returns.

```csharp
byte[] image = await File.ReadAllBytesAsync("example.dll");

await foreach (ResolvedIcon frame in FileIconResolver.ExtractExecutableIconFramesAsync(
    image.LongLength,
    (offset, size) => new MemoryStream(image, (int)offset, size, writable: false),
    1024 * 1024,
    8))
{
    Console.WriteLine($"{frame.Format}: {frame.Data.Length} bytes");
}
```

- ResolveExtension returns the shared GenericFileIcon in SVG format when the desktop cannot answer. ExtractExecutableIconAsync returns null for a non-PE file, a PE with no usable icon group, or a source longer than 64 MiB. Damaged headers are swallowed by the reader, so the Executable\* exception types are caught internally and a caller does not have to handle them.
- Path overloads open the file themselves, so a missing or unreadable path surfaces from the awaited call or during enumeration, and a cancelled token is reported as OperationCanceledException. The range overloads touch no disk: a null callback and a non-positive byte or frame limit are rejected at the call, and a negative length is rejected once enumeration starts.
- ResolveWindowsPath covers an existing file rather than an extension: it returns the shell's serialized ICO on Windows and null elsewhere or for an empty path.
- A result is an IconFileFormat value plus the encoded bytes, and nothing here decodes or draws them; [SkyCD.Media.Imaging](https://github.com/SkyCD/SkyCD.Media.Imaging) converts them for a caller that does not want a codec of its own. Read ResolvedIcon.Format before decoding, because macOS returns TIFF, the Windows shell path returns an ICO the shell serialized, a Linux theme lookup returns the format of the theme file itself (PNG, ICO, BMP, JPEG, SVG, XPM, WebP or TIFF), and PE extraction always returns ICO.
- The returned bytes are shared and memoized per extension and size, so do not write to them; call ClearCache after a theme or association change.
- The size argument must be between 1 and 256 and is only a selection hint: on Windows it chooses between the shell's small and large icon. Extensions use SkyCD.IO.FileSystem.Path.NormalizeExtension; empty or invalid extensions return the generic file icon.
- The executable read side parses bytes only, never loads or runs the image, so it behaves the same on Windows, Linux and macOS. The group overloads yield one ICO per usable icon group in resource-directory order, keep each group's PNG or DIB frames byte-identical, and read all of a group's frames before yielding it; the singular method returns the first usable group.
- ExtractExecutableIconFramesAsync yields one single-frame ICO at a time, ordered by declared area and then bit depth inside each group, and stops once maximumFrameReads payload reads are attempted, including malformed payloads. The byte cap covers group directories and frame payloads only, so PE structural reads and the synthesized ICO header are not charged, and an oversized or missing resource does not consume a frame attempt.
- Independent limits also apply: a resource above 16 MiB is ignored, the frames collected for one group total at most 4 MiB, and the header probe reads a 64-byte window.
- On Linux the provider asks GIO for the default application of the guessed content type and falls back to icon-name maps and the theme inheritance chain; SKYCD\_ICON\_THEME overrides the theme name.


The executable extraction methods also accept caller-owned readable, seekable streams, including remote range-backed streams. They preserve the source position after reads and leave the stream open. For HTTP sources, pass an `HttpClient` and a URI to the frame overload. It uses Espresso3389.HttpStream and rejects full-file responses.

```csharp
await using var source = File.OpenRead("example.exe");
await foreach (ResolvedIcon frame in FileIconResolver.ExtractExecutableIconFramesAsync(
    source, maximumResourceBytes: 16 * 1024, maximumFrameReads: 1))
{
    Console.WriteLine(frame.Data.Length);
}
```

## Testing & Quality

```sh
dotnet restore SkyCD.IO.IconResolver.slnx --locked-mode
dotnet format SkyCD.IO.IconResolver.slnx --verify-no-changes --no-restore --verbosity minimal
dotnet test SkyCD.IO.IconResolver.slnx -c Release --no-restore
dotnet pack src/SkyCD.IO.IconResolver/SkyCD.IO.IconResolver.csproj -c Release --no-restore -o artifacts
```

.github/workflows/ci.yml, displayed as "File icon resolver package", runs on pull requests and on pushes to main and to v\* tags. The package job runs on Linux, Windows and macOS ARM64, and actions/setup-dotnet@v6 installs the .NET SDK version it pins. Tests use xUnit 2.9.3 with Microsoft.NET.Test.Sdk 18.11.0: six test methods, ten cases counting the \[Theory\] rows, in tests/SkyCD.IO.IconResolver.Tests. On macOS, the native test must return TIFF data for a text file association. The desktop test drives the Linux provider with an enabled flag, an injected theme name, search directory and icon-name hook, and asserts byte-for-byte preservation, and the group tests build synthetic resource directories and assert exactly which byte ranges are opened, including malformed candidates and early disposal of the enumerator. Two further gates exist on tags: the build fails unless the tag equals v$(dotnet msbuild src/SkyCD.IO.IconResolver/SkyCD.IO.IconResolver.csproj -getProperty:PackageVersion), and the nupkg is then pushed to NuGet.org using Trusted Publishing with --skip-duplicate. There is no SBOM gate or warnings-as-errors setting in this workflow; NoWarn keeps 1591 off so undocumented internal members do not fail the documentation build.

The build settings live in the project files rather than a shared props file: each project sets its own TargetFramework, Nullable and RestorePackagesWithLockFile, and the library adds GenerateDocumentationFile, which is why the package carries XML documentation. Both projects commit a packages.lock.json with resolved versions and content hashes, and CI restores against them with --locked-mode; the library's lock file covers the two direct references, GirCore.Gio-2.0 at 0.8.1 and Vanara.PInvoke.Shell32 at 5.0.8, plus the twelve transitive packages they pull in. The library project declares no project reference and no package reference to a UI toolkit or an image codec, so nothing here depends on a host application or the plugin SDK. Neither project sets ImplicitUsings, so every source file lists its own using directives. The test assembly reaches the internal providers, the PE reader and the resource walk through InternalsVisibleTo, which the library project grants only to SkyCD.IO.IconResolver.Tests and SkyCD.App.Tests; the second name is the consuming application's own test project, not a package this repository depends on.

## Contributing

- Report a bug at https://github.com/SkyCD/SkyCD.IO.IconResolver/issues/new with the package version, the operating system and desktop theme, and a minimal repro: an extension plus theme, or a small executable. App-level symptoms belong in https://github.com/SkyCD/SkyCD.
- Fix something: open an issue first when none covers it, then branch from main as \<issue\>-\<short-slug\>, one issue per branch.
- Commit messages begin with the issue number in brackets, for example \[11\] Restructure the README with badges and standard sections.
- Before committing, run dotnet format SkyCD.IO.IconResolver.slnx --verify-no-changes.
- PRs target main, start with Fixes #\<issue-number\>: \<issue title\>, and list which commands from Testing & Quality you ran.

The repository is BSD-2-Clause, copyright 2004 MekDrop, and that text is packed with the assembly. Material under other terms is in the section below.

## Third-party licenses

| Component | Role here | License | Upstream |
| --- | --- | --- | --- |
| [GirCore Gio bindings](https://github.com/gircore/gir.core) | desktop association and themed-icon queries on Linux | MIT | gircore/gir.core |
| [Vanara](https://github.com/dahall/Vanara) | shell32 interop behind the Windows lookups | MIT | dahall/Vanara |
| [SkyCD.Plugin.Metadata.Executable](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Executable) | the PE icon reader adapted into Parsing/ | MIT | SkyCD/SkyCD.Plugin.Metadata.Executable |

LICENSE in this repository is a composite, which is why GitHub reports the license as "Other" instead of BSD-2-Clause: the BSD-2-Clause notice, copyright 2004 MekDrop, covers the library, and the MIT notice, copyright 2026 SkyCD contributors, covers the PE icon implementation taken at commit 202e4079 from the first-party plugin repository above. Both texts ship in the package, and there is no separate third-party notices file here. The GirCore and Vanara strings come from each project's own license file and from the MIT expression in its package manifest, and every transitive package in the lock file is from those same two projects. The Linux provider also follows the XDG icon-theme and shared-mime-info specifications, and calls the GIO and shell libraries the operating system supplies; those are platform interfaces and assets of the user's desktop, so none of them is listed as a dependency.
