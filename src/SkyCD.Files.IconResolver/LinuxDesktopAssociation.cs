using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyCD.Files.IconResolver;

internal static class LinuxDesktopAssociation
{
    private static readonly Lazy<bool> GioInitialized = new(() =>
    {
        Gio.Module.Initialize();
        return true;
    });

    internal static IReadOnlyList<string> GetIconNames(string extension)
    {
        if (!OperatingSystem.IsLinux())
        {
            return [];
        }

        try
        {
            _ = GioInitialized.Value;
            var contentType = Gio.Functions.ContentTypeGuess("file." + extension, [], out var uncertain);
            if (uncertain)
            {
                return [];
            }

            var application = Gio.AppInfoHelper.GetDefaultForType(contentType, mustSupportUris: false);
            using var applicationLifetime = application as IDisposable;
            var icon = application?.GetIcon();
            using var iconLifetime = icon as IDisposable;
            return icon switch
            {
                Gio.ThemedIcon themed => themed.GetNames().Where(IsThemeIconName).ToArray(),
                Gio.FileIcon file => GetIconPath(file),
                _ => []
            };
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or TypeInitializationException)
        {
            return [];
        }
    }

    private static bool IsThemeIconName(string name) =>
        name.Length > 0 && name.IndexOfAny(['/', '\\']) < 0 && name is not "." and not "..";

    private static IReadOnlyList<string> GetIconPath(Gio.FileIcon icon)
    {
        var file = icon.GetFile();
        using var lifetime = file as IDisposable;
        return file.GetPath() is { Length: > 0 } path ? [path] : [];
    }
}
