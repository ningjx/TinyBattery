using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using TinyBattery.Abstractions.Plugins;
using TinyBattery.Abstractions.Settings;
using TinyBattery.App.Plugins;
using TinyBattery.Infrastructure.Paths;
using TinyBattery.Infrastructure.Plugins;

namespace TinyBattery.App.Tests;

public sealed class BundledPluginInstallerTests
{
    [Fact]
    public void Install_WritesBundledLofreeDevice()
    {
        var root = CreateRoot();
        try
        {
            var paths = new AppPaths(root);
            var catalog = new PluginAssetCatalog();
            var installer = new BundledPluginInstaller(
                paths,
                catalog,
                new FakeSettingsStore(),
                new RecordingRegistrar(),
                NullLogger<BundledPluginInstaller>.Instance);

            installer.Install();

            var lofreePath = Assert.Single(
                catalog.DeviceDefinitionPaths,
                path => path.EndsWith(
                    Path.Combine("lofree", "devices", "lofree.flow-lite.json"),
                    StringComparison.OrdinalIgnoreCase));
            Assert.True(File.Exists(lofreePath));
            Assert.Contains("\"id\": \"lofree.flow-lite\"", File.ReadAllText(lofreePath));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void Install_WritesBundledMchoseDevice()
    {
        var root = CreateRoot();
        try
        {
            var paths = new AppPaths(root);
            var catalog = new PluginAssetCatalog();
            var installer = new BundledPluginInstaller(
                paths,
                catalog,
                new FakeSettingsStore(),
                new RecordingRegistrar(),
                NullLogger<BundledPluginInstaller>.Instance);

            installer.Install();

            var mchosePath = Assert.Single(
                catalog.DeviceDefinitionPaths,
                path => path.EndsWith(
                    Path.Combine("mchose", "devices", "mchose.a7-v3-pro.json"),
                    StringComparison.OrdinalIgnoreCase));
            Assert.True(File.Exists(mchosePath));
            Assert.Contains("\"id\": \"mchose.a7-v3-pro\"", File.ReadAllText(mchosePath));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void Install_WritesBundledClassicTheme()
    {
        var root = CreateRoot();
        try
        {
            var paths = new AppPaths(root);
            var catalog = new PluginAssetCatalog();
            var installer = new BundledPluginInstaller(
                paths,
                catalog,
                new FakeSettingsStore(),
                new RecordingRegistrar(),
                NullLogger<BundledPluginInstaller>.Instance);

            installer.Install();

            var themePath = Assert.Single(
                catalog.ThemeManifestPaths,
                path => path.EndsWith(
                    Path.Combine("classic-theme", "theme.json"),
                    StringComparison.OrdinalIgnoreCase));
            Assert.True(File.Exists(themePath));
            var json = File.ReadAllText(themePath);
            Assert.Contains("\"id\": \"classic\"", json);
            Assert.Contains("\"kind\": \"classic\"", json);
            Assert.False(
                File.Exists(Path.Combine(Path.GetDirectoryName(themePath)!, "icon.svg")));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void Install_RespectsExternalLofreePlugin()
    {
        var root = CreateRoot();
        try
        {
            var paths = new AppPaths(root);
            Directory.CreateDirectory(Path.Combine(paths.PluginsDirectory, "lofree"));
            File.WriteAllText(
                Path.Combine(paths.PluginsDirectory, "lofree", "plugin.json"),
                "{}");
            var catalog = new PluginAssetCatalog();
            var installer = new BundledPluginInstaller(
                paths,
                catalog,
                new FakeSettingsStore(),
                new RecordingRegistrar(),
                NullLogger<BundledPluginInstaller>.Instance);

            installer.Install();

            Assert.DoesNotContain(
                catalog.DeviceDefinitionPaths,
                path => path.Contains($"{Path.DirectorySeparatorChar}lofree{Path.DirectorySeparatorChar}devices{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void Install_RespectsCustomPluginDirectory()
    {
        var root = CreateRoot();
        try
        {
            var paths = new AppPaths(root);
            var custom = Path.Combine(root, "custom-plugins");
            Directory.CreateDirectory(Path.Combine(custom, "lofree"));
            File.WriteAllText(
                Path.Combine(custom, "lofree", "plugin.json"),
                "{}");
            var settings = new FakeSettingsStore
            {
                Current = new UserSettings { PluginDirectory = custom },
            };
            var catalog = new PluginAssetCatalog();
            var installer = new BundledPluginInstaller(
                paths,
                catalog,
                settings,
                new RecordingRegistrar(),
                NullLogger<BundledPluginInstaller>.Instance);

            installer.Install();

            Assert.DoesNotContain(
                catalog.DeviceDefinitionPaths,
                path => path.Contains(
                    $"{Path.DirectorySeparatorChar}lofree{Path.DirectorySeparatorChar}devices{Path.DirectorySeparatorChar}",
                    StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    private static string CreateRoot() =>
        Path.Combine(Path.GetTempPath(), "TinyBattery.Tests", Guid.NewGuid().ToString("N"));

    private static void DeleteRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class RecordingRegistrar : IBuiltInPluginRegistrar
    {
        public void Register(ITinyBatteryPlugin plugin, string pluginDirectory)
        {
        }
    }

    private sealed class FakeSettingsStore : IUserSettingsStore
    {
        public UserSettings Current { get; set; } = new();

        public Task LoadAsync(CancellationToken ct) => Task.CompletedTask;

        public Task SaveAsync(UserSettings settings, CancellationToken ct)
        {
            Current = settings;
            return Task.CompletedTask;
        }
    }
}
