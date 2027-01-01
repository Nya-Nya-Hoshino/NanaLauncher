using System.Buffers.Binary;
using System.Text;
using NanaLauncher.Helpers;
using NanaLauncher.Services;
using Xunit;

namespace NanaLauncher.PluginTests;

public sealed class FufuMigrationTests : IDisposable
{
    private readonly string _fixture = Path.Combine(Path.GetTempPath(),
        "nana-fufu-migration-test-" + Guid.NewGuid().ToString("N"));

    public FufuMigrationTests()
    {
        Directory.CreateDirectory(_fixture);
    }

    [Fact]
    public void Migration_preserves_payloads_and_adds_version_metadata()
    {
        var sourceRoot = Path.Combine(_fixture, "fufu");
        var sourcePlugins = Path.Combine(sourceRoot, "Plugins");
        var sample = Path.Combine(sourcePlugins, "Sample");
        var old = Path.Combine(sourcePlugins, "Old");
        Directory.CreateDirectory(sample);
        Directory.CreateDirectory(old);
        Directory.CreateDirectory(Path.Combine(sourcePlugins, "Presets"));
        File.WriteAllText(Path.Combine(sample, "config.ini"),
            "[General]\nName = Sample\nDescription = Demo\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(old, "config.ini"),
            "[General]\nName = Old\nGameVersion = 7.2.*\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(sample, "heartbeat.log"), "runtime noise");
        File.WriteAllText(Path.Combine(sourcePlugins, "Presets", "sample.json"),
            "{\"Id\":\"sample\",\"ConfigData\":{}}");
        File.WriteAllText(Path.Combine(sourcePlugins, "offset.json"), "<html>not json</html>");
        File.WriteAllBytes(Path.Combine(sample, "sample.dll"), CreatePe(isDll: true));
        File.WriteAllBytes(Path.Combine(old, "old.dll"), CreatePe(isDll: true));

        var loader = CreatePe(isDll: true);
        Encoding.ASCII.GetBytes("LaunchGameAndInject_GetDefaultDllPath_ValidateGamePath")
            .CopyTo(loader, 0x200);
        File.WriteAllBytes(Path.Combine(sourceRoot, "Launcher.dll"), loader);

        var target = Path.Combine(_fixture, "target");
        var presets = Path.Combine(target, "Data", "PluginPresets");
        var state = Path.Combine(_fixture, "state");
        Directory.CreateDirectory(target);

        var inspection = FufuMigrationService.InspectCore(sourceRoot, target, presets, "7.3.0");
        Assert.Equal(2, inspection.Items.Count);
        var sampleItem = Assert.Single(inspection.Items, item => item.FolderName == "Sample");
        var oldItem = Assert.Single(inspection.Items, item => item.FolderName == "Old");
        Assert.Equal(FufuMigrationAction.Install, sampleItem.Action);
        Assert.Equal("7.3.*", sampleItem.GameVersionRule);
        Assert.Equal(FufuMigrationAction.SkipIncompatible, oldItem.Action);
        Assert.Equal(FufuMigrationAction.Install, inspection.LoaderAction);
        Assert.Equal(1, inspection.PresetFileCount);
        Assert.False(inspection.OffsetJsonValid);

        var planBefore = PluginInjectionPlanService.Build(Path.Combine(target, "Plugins"), "7.3.0");
        Assert.Empty(planBefore.Entries);

        var result = FufuMigrationService.MigrateCore(inspection, state, includeLoader: true,
            includePresets: true);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Errors));
        Assert.Single(result.MigratedItems);
        Assert.True(result.LoaderCopied);
        Assert.Equal(1, result.PresetFilesCopied);
        Assert.True(File.Exists(Path.Combine(target, "Plugins", "Sample", "sample.dll")));
        Assert.False(File.Exists(Path.Combine(target, "Plugins", "Sample", "heartbeat.log")));
        Assert.False(File.Exists(Path.Combine(target, "Plugins", "offset.json")));
        Assert.True(File.Exists(Path.Combine(target, "Launcher.dll")));
        Assert.True(File.Exists(result.ReportPath));
        Assert.True(Directory.Exists(result.BackupDirectory));
        Assert.True(File.Exists(Path.Combine(presets, "sample.json")));

        var targetConfig = File.ReadAllText(Path.Combine(target, "Plugins", "Sample", "config.ini"));
        Assert.Contains("File = sample.dll", targetConfig);
        Assert.Contains("GameVersion = 7.3.*", targetConfig);

        var again = FufuMigrationService.InspectCore(sourceRoot, target, presets, "7.3.0");
        Assert.Equal(FufuMigrationAction.SkipSame,
            Assert.Single(again.Items, item => item.FolderName == "Sample").Action);

        var plan = PluginInjectionPlanService.Build(Path.Combine(target, "Plugins"), "7.3.0");
        Assert.True(plan.IsValid);
        Assert.True(plan.NativeScanSafe);
        Assert.Equal("Sample", Assert.Single(plan.Entries).PluginId);

        var blocked = PluginInjectionPlanService.Build(Path.Combine(target, "Plugins"), "7.4.0");
        Assert.Empty(blocked.Entries);
        Assert.NotEmpty(blocked.Warnings);

        var overridePlan = PluginInjectionPlanService.Build(Path.Combine(target, "Plugins"), "7.4.0",
            ignoreVersionRestriction: true);
        Assert.Single(overridePlan.Entries);
    }

    [Fact]
    public void Legacy_fufu_main_plugin_is_migrated_to_nana_names()
    {
        var sourceRoot = Path.Combine(_fixture, "fufu-legacy");
        var sourcePlugin = Path.Combine(sourceRoot, "Plugins", "FuFuPlugin");
        Directory.CreateDirectory(sourcePlugin);
        Directory.CreateDirectory(Path.Combine(sourceRoot, "Plugins", "Presets", "FuFuPlugin"));
        File.WriteAllText(Path.Combine(sourcePlugin, "config.ini"),
            "[General]\nName = FufuLauncher-Plugin\nFile = FufuLauncher.UnlockerIsland.dll\nGameVersion = 7.3.*\n",
            new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(sourcePlugin, "FufuLauncher.UnlockerIsland.dll"),
            CreatePe(isDll: true));
        File.WriteAllText(Path.Combine(sourceRoot, "Plugins", "Presets", "FuFuPlugin", "sample.json"),
            "{\"Id\":\"sample\",\"ConfigData\":{}}");

        var target = Path.Combine(_fixture, "target-legacy");
        var presets = Path.Combine(target, "Data", "PluginPresets");
        Directory.CreateDirectory(target);
        var inspection = FufuMigrationService.InspectCore(sourceRoot, target, presets, "7.3.0");
        var item = Assert.Single(inspection.Items);
        Assert.Equal("NanaPlugin", item.FolderName);
        Assert.Equal("NanaLauncher-Plugin", item.DisplayName);
        Assert.Equal("NanaLauncher.UnlockerIsland.dll", item.DllFileName);

        var result = FufuMigrationService.MigrateCore(inspection, Path.Combine(_fixture, "state-legacy"),
            includeLoader: false, includePresets: true);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Errors));
        var targetPlugin = Path.Combine(target, "Plugins", "NanaPlugin");
        Assert.True(File.Exists(Path.Combine(targetPlugin, "NanaLauncher.UnlockerIsland.dll")));
        Assert.False(File.Exists(Path.Combine(targetPlugin, "FufuLauncher.UnlockerIsland.dll")));
        Assert.False(Directory.Exists(Path.Combine(target, "Plugins", "FuFuPlugin")));
        var config = File.ReadAllText(Path.Combine(targetPlugin, "config.ini"));
        Assert.Contains("Name = NanaLauncher-Plugin", config);
        Assert.Contains("File = NanaLauncher.UnlockerIsland.dll", config);
        Assert.True(File.Exists(Path.Combine(presets, "NanaPlugin", "sample.json")));
        Assert.False(Directory.Exists(Path.Combine(presets, "FuFuPlugin")));
    }

    [Fact]
    public void Paths_and_dll_ambiguity_are_rejected()
    {
        var sourceRoot = Path.Combine(_fixture, "fufu-invalid");
        var plugins = Path.Combine(sourceRoot, "Plugins");
        var ambiguous = Path.Combine(plugins, "Ambiguous");
        Directory.CreateDirectory(ambiguous);
        File.WriteAllText(Path.Combine(ambiguous, "config.ini"), "[General]\nName = Ambiguous\n");
        File.WriteAllBytes(Path.Combine(ambiguous, "one.dll"), CreatePe(isDll: true));
        File.WriteAllBytes(Path.Combine(ambiguous, "two.dll"), CreatePe(isDll: true));

        var target = Path.Combine(_fixture, "target-invalid");
        Directory.CreateDirectory(target);
        var inspection = FufuMigrationService.InspectCore(sourceRoot, target, null, "7.3.0");
        Assert.Equal(FufuMigrationAction.SkipAmbiguous, Assert.Single(inspection.Items).Action);
        Assert.Throws<IOException>(() =>
            FufuMigrationService.InspectCore("relative", target, null, "7.3.0"));

        var plan = PluginInjectionPlanService.Build(plugins, "7.3.0");
        Assert.Empty(plan.Entries);
        Assert.NotEmpty(plan.Warnings);
        Assert.False(plan.NativeScanSafe);
    }

    [Fact]
    public void Hook_manifest_is_unique_and_has_verification_anchors()
    {
        var repository = FindRepositoryRoot();
        var manifest = Path.Combine(repository, "FufuLauncher", "Assets", "Plugins", "hooks-7.3.0.json");
        Assert.True(File.Exists(manifest));

        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifest));
        var root = document.RootElement;
        Assert.Equal("7.3.0", root.GetProperty("game").GetProperty("version").GetString());
        var hooks = root.GetProperty("hooks").EnumerateArray().ToList();
        Assert.Equal(19, hooks.Count);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hook in hooks)
        {
            Assert.True(ids.Add(hook.GetProperty("id").GetString()!));
            Assert.NotEmpty(hook.GetProperty("owner").GetString()!);
            Assert.NotEmpty(hook.GetProperty("addressStrategy").GetString()!);
            Assert.NotEmpty(hook.GetProperty("evidence").EnumerateArray());
        }

        var markers = root.GetProperty("verification").GetProperty("pluginGuard").EnumerateArray()
            .Select(item => item.GetString()!).ToList();
        Assert.Contains(markers, marker => marker.Contains("GenshinImpact 7.3", StringComparison.Ordinal));
        Assert.Equal(3, root.GetProperty("sources").EnumerateObject().Count());

        var config = Path.Combine(repository, "FufuLauncher", "Plugins", "NanaPlugin", "config.ini");
        Assert.True(File.Exists(config));
        var sections = new IniFile(config).ReadAll().Keys.Where(key => key is not "General" and not "DEV")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var required = hooks.SelectMany(hook => hook.GetProperty("config").EnumerateArray()
                .Select(item => item.GetString()!))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var optional = hooks.SelectMany(hook => hook.TryGetProperty("optionalConfig", out var values)
                ? values.EnumerateArray().Select(item => item.GetString()!)
                : Enumerable.Empty<string>())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.All(required, key => Assert.Contains(key, sections));
        Assert.All(sections, key => Assert.Contains(key, required.Concat(optional)));
        Assert.True(root.GetProperty("sources").GetProperty("mainPlugin")
            .GetProperty("bundledInRelease").GetBoolean());
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_fixture)) Directory.Delete(_fixture, true);
        }
        catch (Exception)
        {
        }
    }

    private static byte[] CreatePe(bool isDll)
    {
        var bytes = new byte[1024];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x3c), 0x80);
        bytes[0x80] = (byte)'P';
        bytes[0x81] = (byte)'E';
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x84), 0x8664);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x94), 0xf0);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x96),
            isDll ? (ushort)0x2022 : (ushort)0x0022);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x98), 0x20b);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0xd0), 0x1000);
        return bytes;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "FufuLauncher")) &&
                File.Exists(Path.Combine(directory.FullName, "Version.props")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("repository root not found");
    }
}
