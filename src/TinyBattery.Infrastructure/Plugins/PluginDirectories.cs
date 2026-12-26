using System.IO;
using TinyBattery.Abstractions.Paths;

namespace TinyBattery.Infrastructure.Plugins;

public static class PluginDirectories
{
    public static IReadOnlyList<string> Resolve(
        IAppPaths paths,
        string? configuredDirectory)
    {
        if (!string.IsNullOrWhiteSpace(configuredDirectory))
        {
            try
            {
                return [Path.GetFullPath(configuredDirectory.Trim())];
            }
            catch (Exception exception) when (
                exception is ArgumentException
                    or NotSupportedException
                    or PathTooLongException)
            {
            }
        }

        var roots = new List<string>();
        Add(roots, paths.PluginsDirectory);
        Add(roots, PluginLoader.PortablePluginsDirectory());
        Add(roots, Path.Combine(AppContext.BaseDirectory, "plugins"));
        return roots;
    }

    private static void Add(List<string> roots, string path)
    {
        var normalized = Path.GetFullPath(path);
        if (!roots.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            roots.Add(normalized);
        }
    }
}
