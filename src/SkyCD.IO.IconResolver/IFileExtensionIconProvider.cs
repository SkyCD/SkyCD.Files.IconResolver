
namespace SkyCD.IO.IconResolver;

internal interface IFileExtensionIconProvider
{
    ResolvedIcon? ResolveExtensionIcon(string extension, int pixelSize = 16);
}
