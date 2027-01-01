using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using FufuLauncher.Helpers;

namespace FufuLauncher.Services;

public enum FufuMigrationAction
{
    Install,
    Update,
    SkipSame,
    SkipNoDll,
    SkipAmbiguous,
    SkipInvalid,
    SkipIncompatible
}

public sealed record FufuMigrationItem(
    string FolderName,
    string DisplayName,
    string SourceDirectory,
    string TargetDirectory,
    string? DllFileName,
    string? ConfigFileName,
    string? ConfigVersion,
    string? GameVersionRule,
    bool Enabled,
    bool Compatible,
    FufuMigrationAction Action,
    string? MainDllSha256,
    IReadOnlyList<string> Files,
    long Bytes)
{
    public string ActionText => Action switch
    {
        FufuMigrationAction.Install => Enabled ? "安装" : "安装（禁用）",
        FufuMigrationAction.Update => Enabled ? "更新" : "更新（禁用）",
        FufuMigrationAction.SkipSame => "已是最新",
        FufuMigrationAction.SkipNoDll => "无 DLL",
        FufuMigrationAction.SkipAmbiguous => "多个 DLL，无法确认注入目标",
        FufuMigrationAction.SkipInvalid => "DLL 无效",
        FufuMigrationAction.SkipIncompatible => "与当前游戏版本不兼容",
        _ => Action.ToString()
    };

    public bool HasChanges => Action is FufuMigrationAction.Install or FufuMigrationAction.Update;
}

public sealed record FufuMigrationInspection(
    string SourceRoot,
    string TargetBaseDirectory,
    string TargetPluginsDirectory,
    string PresetsTargetDirectory,
    string? GameVersion,
    IReadOnlyList<FufuMigrationItem> Items,
    bool LoaderPresent,
    string? LoaderPath,
    string? LoaderSha256,
    FufuMigrationAction LoaderAction,
    int PresetFileCount,
    bool OffsetJsonPresent,
    bool OffsetJsonValid,
    IReadOnlyList<string> Warnings,
    DateTimeOffset InspectedAt)
{
    public bool CanMigrate =>
        Items.Any(item => item.HasChanges) ||
        LoaderAction is FufuMigrationAction.Install or FufuMigrationAction.Update ||
        PresetFileCount > 0 ||
        (OffsetJsonPresent && OffsetJsonValid);

    public int PendingPluginCount => Items.Count(item => item.HasChanges);

    public string Summary
    {
        get
        {
            var builder = new StringBuilder();
            builder.AppendLine($"Fufu 源目录：{SourceRoot}");
            builder.AppendLine($"目标插件目录：{TargetPluginsDirectory}");
            builder.AppendLine($"当前游戏版本：{(string.IsNullOrWhiteSpace(GameVersion) ? "未检测到" : GameVersion)}");

            if (Items.Count == 0)
            {
                builder.AppendLine("源目录中没有发现带 DLL 的插件。");
            }
            else
            {
                foreach (var item in Items)
                {
                    var version = string.IsNullOrWhiteSpace(item.GameVersionRule) ? "未标注" : item.GameVersionRule;
                    builder.AppendLine($"[{item.ActionText}] {item.DisplayName} · {item.DllFileName ?? "无主 DLL"} · 适用版本 {version}");
                }
            }

            builder.AppendLine(LoaderPresent
                ? $"原生注入器：{FufuMigrationService.GetActionText(LoaderAction)}（{LoaderSha256?[..12]}…）"
                : "原生注入器：未发现，将使用内置受管注入器");
            builder.AppendLine($"预设文件：{PresetFileCount} 个");
            builder.AppendLine(OffsetJsonPresent
                ? (OffsetJsonValid ? "offset.json：有效" : "offset.json：不是有效 JSON，将忽略")
                : "offset.json：未发现");

            foreach (var warning in Warnings)
            {
                builder.AppendLine($"注意：{warning}");
            }

            return builder.ToString().TrimEnd();
        }
    }
}

public sealed record FufuMigrationResult(
    bool Success,
    string Message,
    FufuMigrationInspection Inspection,
    IReadOnlyList<FufuMigrationItem> MigratedItems,
    bool LoaderCopied,
    int PresetFilesCopied,
    bool OffsetJsonCopied,
    string BackupDirectory,
    string ReportPath,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Imports plugin payloads and the optional injection helper from a local FufuLauncher installation.
/// Source files are read only. Credentials and launcher account configuration are never copied.
/// </summary>
public static class FufuMigrationService
{
    public const string DefaultFufuRoot = @"E:\Game\Fufu\FufuLauncher";
    private const string LegacyMainPluginFolderName = "FuFuPlugin";
    private const string LegacyMainPluginDllName = "FufuLauncher.UnlockerIsland.dll";
    private const string LegacyMainPluginDisplayName = "FufuLauncher-Plugin";
    private const string MainPluginDisplayName = "NanaLauncher-Plugin";
    private const int MaxPluginBytes = 512 * 1024 * 1024;
    private const int MaxVersionScanBytes = 32 * 1024 * 1024;

    public static string Preference => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NanaLauncher", "external-inventory.txt");

    private static readonly Regex GameVersionMarker = new(
        @"GenshinImpact\s+(?<version>\d+\.\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly IReadOnlyDictionary<string, string> KnownGameVersionRules =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // NanaLauncher.UnlockerIsland.dll build checked for Genshin 7.3 (UPX packed).
            ["481675B3E3DBD6979DF03CF4988326A741A676E4DD51424645FF6823196F3045"] = "7.3.*",
            // DX11 general overlay plugin, not tied to a game content version.
            ["78F08FD138F25FA6EB33FC4BFF5E40EECEC149FED49F1A63F2B14F93AACD84F8"] = "*"
        };

    private static readonly JsonSerializerOptions ReportJsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string ReadPreference()
    {
        try
        {
            return File.Exists(Preference) ? File.ReadAllText(Preference).Trim().Trim('"') : string.Empty;
        }
        catch (Exception ex)
        {
            DebugLog.Info("FufuMigrationService", $"Failed to read source preference: {ex.Message}");
            return string.Empty;
        }
    }

    public static string FindDefaultRoot()
    {
        var configured = ReadPreference();
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
        {
            // Older builds of this dialog stored the Plugins folder rather than the launcher root.
            return Path.GetFileName(configured).Equals("Plugins", StringComparison.OrdinalIgnoreCase) &&
                   Directory.Exists(Path.Combine(Path.GetDirectoryName(configured)!, "Plugins"))
                ? Path.GetDirectoryName(configured)!
                : configured;
        }

        if (Directory.Exists(DefaultFufuRoot)) return DefaultFufuRoot;

        foreach (var candidate in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                         "FufuLauncher", "FufuLauncher"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FufuLauncher")
                 })
        {
            if (Directory.Exists(candidate)) return candidate;
        }

        return DefaultFufuRoot;
    }

    public static void SavePreference(string sourceRoot)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Preference)!);
        File.WriteAllText(Preference, sourceRoot.Trim().Trim('"'), new UTF8Encoding(false));
    }

    public static FufuMigrationInspection Inspect(string sourceRoot)
    {
        var targetBase = Path.GetFullPath(AppContext.BaseDirectory);
        return InspectCore(sourceRoot, targetBase, AppPaths.PluginPresetsDir,
            PluginGameVersionGuard.ResolveInstalledGameVersion());
    }

    public static FufuMigrationInspection InspectCore(
        string sourceRoot,
        string targetBaseDirectory,
        string? presetsTargetDirectory,
        string? gameVersion)
    {
        sourceRoot = NormalizeExistingDirectory(sourceRoot, "请选择本机已有的 FufuLauncher 目录。");
        if (!Directory.Exists(Path.Combine(sourceRoot, "Plugins")) &&
            Path.GetFileName(sourceRoot).Equals("Plugins", StringComparison.OrdinalIgnoreCase) &&
            Directory.Exists(Path.Combine(Path.GetDirectoryName(sourceRoot)!, "Plugins")))
        {
            sourceRoot = Path.GetDirectoryName(sourceRoot)!;
        }

        targetBaseDirectory = NormalizeDirectoryPath(targetBaseDirectory, "目标安装目录无效。");
        if (IsSameOrUnder(targetBaseDirectory, sourceRoot))
        {
            throw new IOException("目标目录不能位于 Fufu 源目录内部。");
        }

        var targetPlugins = Path.Combine(targetBaseDirectory, "Plugins");
        var presetsTarget = string.IsNullOrWhiteSpace(presetsTargetDirectory)
            ? Path.Combine(targetBaseDirectory, "Data", "PluginPresets")
            : NormalizeDirectoryPath(presetsTargetDirectory, "预置目标目录无效。");
        var sourcePlugins = Path.Combine(sourceRoot, "Plugins");
        var warnings = new List<string>();

        if (!Directory.Exists(sourcePlugins))
        {
            warnings.Add("源目录缺少 Plugins 子目录。");
            return new FufuMigrationInspection(sourceRoot, targetBaseDirectory, targetPlugins, presetsTarget,
                gameVersion, Array.Empty<FufuMigrationItem>(), false, null, null, FufuMigrationAction.SkipNoDll,
                0, false, false, warnings, DateTimeOffset.Now);
        }

        var items = new List<FufuMigrationItem>();
        foreach (var directory in Directory.EnumerateDirectories(sourcePlugins)
                     .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var folder = Path.GetFileName(directory);
            if (folder.Equals("Presets", StringComparison.OrdinalIgnoreCase) ||
                folder.StartsWith('.') || IsReparsePoint(directory))
            {
                continue;
            }

            items.Add(InspectPlugin(directory, targetPlugins, gameVersion));
        }

        var loaderPath = Path.Combine(sourceRoot, "Launcher.dll");
        var loaderPresent = false;
        string? loaderHash = null;
        var loaderAction = FufuMigrationAction.SkipNoDll;
        if (File.Exists(loaderPath) && !IsReparsePoint(loaderPath))
        {
            if (IsFufuLoader(loaderPath, out var loaderError))
            {
                loaderPresent = true;
                loaderHash = HashFile(loaderPath);
                var targetLoader = Path.Combine(targetBaseDirectory, "Launcher.dll");
                loaderAction = ActionForSingleFile(loaderPath, targetLoader, loaderHash);
            }
            else
            {
                warnings.Add($"Launcher.dll 未迁移：{loaderError}");
            }
        }

        var presetsSource = Path.Combine(sourcePlugins, "Presets");
        var presetCount = Directory.Exists(presetsSource)
            ? CountPendingPresetFiles(presetsSource, presetsTarget)
            : 0;

        var offsetPath = Path.Combine(sourcePlugins, "offset.json");
        var offsetPresent = File.Exists(offsetPath);
        var offsetValid = false;
        if (offsetPresent)
        {
            try
            {
                using var _ = JsonDocument.Parse(File.ReadAllText(offsetPath));
                offsetValid = true;
            }
            catch (Exception)
            {
                warnings.Add("Plugins\\offset.json 不是有效 JSON，已跳过；不会阻止其他插件迁移。");
            }
        }

        return new FufuMigrationInspection(sourceRoot, targetBaseDirectory, targetPlugins, presetsTarget,
            gameVersion, items, loaderPresent, loaderPresent ? loaderPath : null, loaderHash, loaderAction,
            presetCount, offsetPresent, offsetValid, warnings, DateTimeOffset.Now);
    }

    public static FufuMigrationResult Migrate(FufuMigrationInspection inspection)
    {
        var stateDirectory = AppPaths.DataDir;
        return MigrateCore(inspection, stateDirectory, includeLoader: true, includePresets: true);
    }

    public static FufuMigrationResult MigrateCore(
        FufuMigrationInspection inspection,
        string stateDirectory,
        bool includeLoader = true,
        bool includePresets = true)
    {
        ArgumentNullException.ThrowIfNull(inspection);
        stateDirectory = NormalizeDirectoryPath(stateDirectory, "迁移状态目录无效。");
        if (!Directory.Exists(inspection.SourceRoot) || !Directory.Exists(inspection.TargetBaseDirectory))
        {
            throw new IOException("迁移源目录或目标目录不存在。");
        }

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmssfff");
        var migrationRoot = Path.Combine(stateDirectory, "FufuMigration");
        var backupRoot = Path.Combine(migrationRoot, "backups", stamp);
        var stagingRoot = Path.Combine(inspection.TargetBaseDirectory, "Data", ".fufu-migration",
            stamp + "-" + Guid.NewGuid().ToString("N")[..6]);
        var reportsRoot = Path.Combine(migrationRoot, "reports");
        var errors = new List<string>();
        var warnings = new List<string>(inspection.Warnings);
        var migrated = new List<FufuMigrationItem>();
        var copiedPresets = 0;
        var loaderCopied = false;
        var offsetCopied = false;

        Directory.CreateDirectory(backupRoot);
        Directory.CreateDirectory(reportsRoot);
        Directory.CreateDirectory(stagingRoot);

        try
        {
            foreach (var item in inspection.Items.Where(item => item.HasChanges))
            {
                try
                {
                    if (!Directory.Exists(item.SourceDirectory))
                    {
                        errors.Add($"{item.FolderName}：源目录已不存在。");
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(item.DllFileName))
                    {
                        errors.Add($"{item.FolderName}：缺少可注入的 DLL。");
                        continue;
                    }

                    var stagedDirectory = Path.Combine(stagingRoot, "Plugins", item.FolderName);
                    CopyDirectory(item.SourceDirectory, stagedDirectory, skipLogs: true);
                    RenameLegacyMainPluginPayload(stagedDirectory, item);
                    ApplyMigrationConfig(stagedDirectory, item);
                    ValidateStagedPlugin(stagedDirectory, item);

                    var backupDirectory = Path.Combine(backupRoot, "Plugins", item.FolderName);
                    var displacedDirectory = Path.Combine(stagingRoot, "displaced", item.FolderName);
                    Directory.CreateDirectory(Path.GetDirectoryName(item.TargetDirectory)!);
                    if (Directory.Exists(item.TargetDirectory))
                    {
                        CopyDirectory(item.TargetDirectory, backupDirectory, skipLogs: false);
                        ClearReadOnlyAttributes(item.TargetDirectory);
                        Directory.CreateDirectory(Path.GetDirectoryName(displacedDirectory)!);
                        Directory.Move(item.TargetDirectory, displacedDirectory);
                    }

                    try
                    {
                        MoveDirectory(stagedDirectory, item.TargetDirectory);
                    }
                    catch
                    {
                        if (Directory.Exists(displacedDirectory) && !Directory.Exists(item.TargetDirectory))
                        {
                            try
                            {
                                Directory.Move(displacedDirectory, item.TargetDirectory);
                            }
                            catch (Exception restoreException)
                            {
                                throw new IOException(
                                    $"替换失败且旧目录恢复失败：{restoreException.Message}。备份位于 {backupDirectory}",
                                    restoreException);
                            }
                        }

                        throw;
                    }

                    migrated.Add(item);
                }
                catch (Exception ex)
                {
                    errors.Add($"{item.FolderName}：{ex.Message}");
                    DebugLog.Info("FufuMigrationService",
                        $"Failed to migrate plugin '{item.FolderName}': {ex}");
                }
            }

            if (inspection.OffsetJsonPresent && inspection.OffsetJsonValid)
            {
                var sourceOffset = Path.Combine(inspection.SourceRoot, "Plugins", "offset.json");
                var targetOffset = Path.Combine(inspection.TargetPluginsDirectory, "offset.json");
                try
                {
                    Directory.CreateDirectory(inspection.TargetPluginsDirectory);
                    File.Copy(sourceOffset, targetOffset, true);
                    offsetCopied = true;
                }
                catch (Exception ex)
                {
                    warnings.Add($"offset.json 未复制：{ex.Message}");
                }
            }

            if (includePresets && inspection.PresetFileCount > 0)
            {
                var sourcePresets = Path.Combine(inspection.SourceRoot, "Plugins", "Presets");
                var presetBackup = Path.Combine(backupRoot, "Presets");
                if (Directory.Exists(sourcePresets))
                {
                    foreach (var sourceFile in EnumerateFiles(sourcePresets))
                    {
                        try
                        {
                            var relative = MapPresetRelativePath(Path.GetRelativePath(sourcePresets, sourceFile));
                            var targetFile = Path.Combine(inspection.PresetsTargetDirectory, relative);
                            Directory.CreateDirectory(Path.GetDirectoryName(targetFile)!);
                            if (File.Exists(targetFile) &&
                                string.Equals(HashFile(sourceFile), HashFile(targetFile),
                                    StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            if (File.Exists(targetFile))
                            {
                                var backupFile = Path.Combine(presetBackup, relative);
                                Directory.CreateDirectory(Path.GetDirectoryName(backupFile)!);
                                File.Copy(targetFile, backupFile, true);
                            }

                            File.Copy(sourceFile, targetFile, true);
                            copiedPresets++;
                        }
                        catch (Exception ex)
                        {
                            warnings.Add($"预置文件未复制：{Path.GetFileName(sourceFile)}：{ex.Message}");
                        }
                    }
                }
            }

            if (includeLoader && inspection.LoaderPresent &&
                string.Equals(inspection.LoaderPath, Path.Combine(inspection.SourceRoot, "Launcher.dll"),
                    StringComparison.OrdinalIgnoreCase) &&
                inspection.LoaderAction is FufuMigrationAction.Install or FufuMigrationAction.Update)
            {
                var targetLoader = Path.Combine(inspection.TargetBaseDirectory, "Launcher.dll");
                try
                {
                    if (File.Exists(targetLoader))
                    {
                        var loaderBackup = Path.Combine(backupRoot, "Launcher.dll");
                        File.Copy(targetLoader, loaderBackup, true);
                    }

                    var pending = targetLoader + ".nana-pending";
                    File.Copy(inspection.LoaderPath!, pending, true);
                    var keepPending = false;
                    try
                    {
                        File.Move(pending, targetLoader, true);
                        loaderCopied = true;
                    }
                    catch (IOException) when (File.Exists(pending))
                    {
                        keepPending = true;
                        warnings.Add("Launcher.dll 当前被占用，已保留为 Launcher.dll.nana-pending；内置受管注入器仍可使用，重启后再替换。");
                    }
                    finally
                    {
                        if (!keepPending && File.Exists(pending)) File.Delete(pending);
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add($"Launcher.dll 未迁移：{ex.Message}；内置受管注入器仍可使用。");
                }
            }

            var success = errors.Count == 0;
            var message = success
                ? $"迁移完成：{migrated.Count} 个插件、{copiedPresets} 个预置文件{(loaderCopied ? "和原生注入器" : string.Empty)}。"
                : $"迁移部分完成：{migrated.Count} 个插件成功，{errors.Count} 项失败。";

            var reportPath = Path.Combine(reportsRoot, stamp + ".json");
            try
            {
                var report = new
                {
                    generatedAt = DateTimeOffset.Now,
                    success,
                    message,
                    source = inspection.SourceRoot,
                    target = inspection.TargetBaseDirectory,
                    gameVersion = inspection.GameVersion,
                    migrated,
                    loader = new { present = inspection.LoaderPresent, copied = loaderCopied, sha256 = inspection.LoaderSha256 },
                    presets = new { available = inspection.PresetFileCount, copied = copiedPresets },
                    offset = new { valid = inspection.OffsetJsonValid, copied = offsetCopied },
                    warnings,
                    errors
                };
                File.WriteAllText(reportPath, JsonSerializer.Serialize(report, ReportJsonOptions), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                warnings.Add($"迁移报告未能写入：{ex.Message}");
            }

            return new FufuMigrationResult(success, message, inspection, migrated, loaderCopied,
                copiedPresets, offsetCopied, backupRoot, reportPath, errors, warnings);
        }
        finally
        {
            try
            {
                if (Directory.Exists(stagingRoot)) Directory.Delete(stagingRoot, true);
            }
            catch (Exception ex)
            {
                DebugLog.Info("FufuMigrationService", $"Failed to clean migration staging: {ex.Message}");
            }
        }
    }

    public static string GetActionText(FufuMigrationAction action) => action switch
    {
        FufuMigrationAction.Install => "安装",
        FufuMigrationAction.Update => "更新",
        FufuMigrationAction.SkipSame => "已是最新",
        FufuMigrationAction.SkipNoDll => "未发现",
        FufuMigrationAction.SkipAmbiguous => "无法确认注入目标",
        FufuMigrationAction.SkipInvalid => "无效",
        FufuMigrationAction.SkipIncompatible => "不兼容",
        _ => action.ToString()
    };

    private static FufuMigrationItem InspectPlugin(string sourceDirectory, string targetPlugins,
        string? gameVersion)
    {
        var folder = Path.GetFileName(sourceDirectory);
        var isLegacyMainPlugin = folder.Equals(LegacyMainPluginFolderName, StringComparison.OrdinalIgnoreCase);
        var targetFolder = isLegacyMainPlugin ? PluginInjectionResolver.MainPluginFolderName : folder;
        var targetDirectory = Path.Combine(targetPlugins, targetFolder);
        Dictionary<string, Dictionary<string, string>> config = new(StringComparer.OrdinalIgnoreCase);
        var configPath = Path.Combine(sourceDirectory, "config.ini");
        var hasConfig = File.Exists(configPath);
        if (hasConfig)
        {
            try
            {
                config = new IniFile(configPath).ReadAll();
            }
            catch (Exception ex)
            {
                DebugLog.Info("FufuMigrationService", $"Failed to read config for '{folder}': {ex.Message}");
            }
        }

        config.TryGetValue("General", out var general);
        var declaredName = general?.GetValueOrDefault("File")?.Trim();
        var activeDlls = EnumerateTopLevelDlls(sourceDirectory, disabled: false);
        var disabledDlls = EnumerateTopLevelDlls(sourceDirectory, disabled: true);
        var resolution = ResolveMainDll(declaredName, activeDlls, disabledDlls);

        var files = EnumerateMigratableFiles(sourceDirectory)
            .Select(path => Path.GetRelativePath(sourceDirectory, path))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var bytes = files.Sum(path => new FileInfo(Path.Combine(sourceDirectory, path)).Length);
        var displayName = string.IsNullOrWhiteSpace(general?.GetValueOrDefault("Name"))
            ? targetFolder
            : general!["Name"].Trim();
        if (isLegacyMainPlugin &&
            displayName.Equals(LegacyMainPluginDisplayName, StringComparison.OrdinalIgnoreCase))
        {
            displayName = MainPluginDisplayName;
        }

        var configVersion = general?.GetValueOrDefault("Version")?.Trim();

        if (resolution.DllPath == null)
        {
            return new FufuMigrationItem(targetFolder, displayName, sourceDirectory, targetDirectory, null,
                hasConfig ? configPath : null, configVersion, null, false, false, resolution.Action, null,
                files, bytes);
        }

        var dllFileName = Path.GetFileName(resolution.DllPath);
        if (!resolution.Enabled)
        {
            dllFileName = dllFileName[..^".disabled".Length];
            if (!dllFileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) dllFileName += ".dll";
        }

        if (isLegacyMainPlugin &&
            dllFileName.Equals(LegacyMainPluginDllName, StringComparison.OrdinalIgnoreCase))
        {
            dllFileName = PluginInjectionResolver.MainPluginDllName;
        }

        if (!PortableExecutableInspector.IsX64Dll(resolution.DllPath, out var dllError))
        {
            return new FufuMigrationItem(targetFolder, displayName, sourceDirectory, targetDirectory,
                dllFileName, hasConfig ? configPath : null, configVersion, null,
                resolution.Enabled, false, FufuMigrationAction.SkipInvalid, null, files, bytes);
        }

        var hash = HashFile(resolution.DllPath);
        var rule = hasConfig ? PluginGameVersionGuard.ReadSupportRule(configPath) : null;
        if (string.IsNullOrWhiteSpace(rule) && KnownGameVersionRules.TryGetValue(hash, out var knownRule))
        {
            rule = knownRule;
        }

        if (string.IsNullOrWhiteSpace(rule)) rule = DetectGameVersionRule(resolution.DllPath);
        if (string.IsNullOrWhiteSpace(rule) && IsGenericFpsPlugin(folder, resolution.DllPath)) rule = "*";
        if (string.IsNullOrWhiteSpace(rule))
        {
            // Packed plugins hide their version marker from a plain string scan. Bind the migrated
            // payload to the game version it was running with so the next game update disables it
            // until a maintainer verifies and re-imports a newer build.
            rule = GetMinorVersionRule(gameVersion);
        }

        var status = PluginGameVersionGuard.Evaluate(rule, gameVersion);
        var compatible = !status.IsBlocked;

        FufuMigrationAction action;
        if (!compatible)
        {
            action = FufuMigrationAction.SkipIncompatible;
        }
        else if (!Directory.Exists(targetDirectory))
        {
            action = FufuMigrationAction.Install;
        }
        else
        {
            action = TargetMatches(targetDirectory, dllFileName, resolution.Enabled, rule, hash)
                ? FufuMigrationAction.SkipSame
                : FufuMigrationAction.Update;
        }

        return new FufuMigrationItem(targetFolder, displayName, sourceDirectory, targetDirectory,
            dllFileName, hasConfig ? configPath : null, configVersion, rule,
            resolution.Enabled, compatible, action, hash, files, bytes);
    }

    private static (string? DllPath, bool Enabled, FufuMigrationAction Action) ResolveMainDll(
        string? declaredName, IReadOnlyList<string> activeDlls, IReadOnlyList<string> disabledDlls)
    {
        if (!string.IsNullOrWhiteSpace(declaredName))
        {
            var name = Path.GetFileName(declaredName);
            if (!string.IsNullOrWhiteSpace(name))
            {
                var active = activeDlls.FirstOrDefault(path =>
                    string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase));
                if (active != null) return (active, true, FufuMigrationAction.Install);

                var disabled = disabledDlls.FirstOrDefault(path =>
                    string.Equals(Path.GetFileName(path), name + ".disabled", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetFileName(path), Path.GetFileNameWithoutExtension(name) + ".disabled",
                        StringComparison.OrdinalIgnoreCase));
                if (disabled != null) return (disabled, false, FufuMigrationAction.Install);
            }
        }

        if (activeDlls.Count == 1) return (activeDlls[0], true, FufuMigrationAction.Install);
        if (activeDlls.Count > 1)
        {
            return (null, false, FufuMigrationAction.SkipAmbiguous);
        }

        if (disabledDlls.Count == 1) return (disabledDlls[0], false, FufuMigrationAction.Install);
        if (disabledDlls.Count > 1)
        {
            return (null, false, FufuMigrationAction.SkipAmbiguous);
        }

        return (null, false, FufuMigrationAction.SkipNoDll);
    }

    private static List<string> EnumerateTopLevelDlls(string directory, bool disabled)
    {
        try
        {
            return Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
                .Where(path => !IsReparsePoint(path))
                .Where(path =>
                {
                    var name = Path.GetFileName(path);
                    return disabled
                        ? name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) &&
                          name.Contains(".dll", StringComparison.OrdinalIgnoreCase)
                        : name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
                })
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex)
        {
            DebugLog.Info("FufuMigrationService", $"Failed to enumerate DLLs in '{directory}': {ex.Message}");
            return new List<string>();
        }
    }

    private static bool TargetMatches(string targetDirectory, string baseName, bool enabled, string? rule,
        string sourceHash)
    {
        string targetPath;
        if (enabled)
        {
            targetPath = Path.Combine(targetDirectory, baseName);
        }
        else
        {
            var suffixPath = Path.Combine(targetDirectory, baseName + ".disabled");
            var shortPath = Path.Combine(targetDirectory, Path.GetFileNameWithoutExtension(baseName) + ".disabled");
            targetPath = File.Exists(suffixPath) ? suffixPath : shortPath;
        }

        if (!File.Exists(targetPath)) return false;
        if (!string.Equals(HashFile(targetPath), sourceHash, StringComparison.OrdinalIgnoreCase)) return false;

        var targetConfig = Path.Combine(targetDirectory, "config.ini");
        if (!File.Exists(targetConfig)) return false;

        try
        {
            var sections = new IniFile(targetConfig).ReadAll();
            if (!sections.TryGetValue("General", out var general)) return false;
            var declared = general.GetValueOrDefault("File");
            if (string.IsNullOrWhiteSpace(declared) ||
                !string.Equals(Path.GetFileName(declared.Trim()), baseName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(rule))
            {
                var targetRule = PluginGameVersionGuard.ReadSupportRule(targetConfig);
                if (!string.Equals(targetRule, rule, StringComparison.OrdinalIgnoreCase)) return false;
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void ApplyMigrationConfig(string stagedDirectory, FufuMigrationItem item)
    {
        var configPath = Path.Combine(stagedDirectory, "config.ini");
        if (!File.Exists(configPath))
        {
            File.WriteAllText(configPath,
                $"[General]\r\nName = {item.DisplayName}\r\nFile = {item.DllFileName}\r\n",
                new UTF8Encoding(false));
        }
        else
        {
            var sections = new IniFile(configPath).ReadAll();
            if (!sections.ContainsKey("General"))
            {
                File.AppendAllText(configPath,
                    $"\r\n[General]\r\nName = {item.DisplayName}\r\n", new UTF8Encoding(false));
            }
        }

        var updates = new Dictionary<string, Dictionary<string, string>>
        {
            ["General"] = new(StringComparer.OrdinalIgnoreCase)
            {
                ["Name"] = item.DisplayName,
                ["File"] = item.DllFileName!
            }
        };
        if (!string.IsNullOrWhiteSpace(item.GameVersionRule))
        {
            updates["General"]["GameVersion"] = item.GameVersionRule!;
        }

        var ini = new IniFile(configPath);
        ini.UpdateMultiple(updates);
        if (File.Exists(configPath)) File.SetAttributes(configPath, FileAttributes.Normal);
    }

    private static void RenameLegacyMainPluginPayload(string stagedDirectory, FufuMigrationItem item)
    {
        if (!string.Equals(item.DllFileName, PluginInjectionResolver.MainPluginDllName,
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var oldEnabled = Path.Combine(stagedDirectory, LegacyMainPluginDllName);
        var newEnabled = Path.Combine(stagedDirectory, PluginInjectionResolver.MainPluginDllName);
        if (File.Exists(oldEnabled) && !File.Exists(newEnabled))
        {
            File.Move(oldEnabled, newEnabled);
        }

        var legacyBase = Path.GetFileNameWithoutExtension(LegacyMainPluginDllName);
        var newBase = Path.GetFileNameWithoutExtension(PluginInjectionResolver.MainPluginDllName);
        foreach (var (oldName, newName) in new[]
                 {
                     (LegacyMainPluginDllName + ".disabled", PluginInjectionResolver.MainPluginDllName + ".disabled"),
                     (legacyBase + ".disabled", newBase + ".disabled")
                 })
        {
            var oldPath = Path.Combine(stagedDirectory, oldName);
            var newPath = Path.Combine(stagedDirectory, newName);
            if (File.Exists(oldPath) && !File.Exists(newPath))
            {
                File.Move(oldPath, newPath);
            }
        }
    }

    private static string MapPresetRelativePath(string relative)
    {
        var parts = relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
            StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 0 &&
            parts[0].Equals(LegacyMainPluginFolderName, StringComparison.OrdinalIgnoreCase))
        {
            parts[0] = PluginInjectionResolver.MainPluginFolderName;
        }

        return Path.Combine(parts);
    }

    private static void ValidateStagedPlugin(string stagedDirectory, FufuMigrationItem item)
    {
        if (string.IsNullOrWhiteSpace(item.DllFileName))
        {
            throw new InvalidDataException("迁移项的 DLL 名为空。");
        }

        var baseName = item.Enabled ? item.DllFileName : item.DllFileName + ".disabled";
        var shortName = Path.GetFileNameWithoutExtension(item.DllFileName) + ".disabled";
        var stagedDll = Path.Combine(stagedDirectory, baseName);
        if (!File.Exists(stagedDll)) stagedDll = Path.Combine(stagedDirectory, shortName);
        if (!File.Exists(stagedDll)) throw new FileNotFoundException("暂存目录缺少主 DLL。", baseName);
        if (!PortableExecutableInspector.IsX64Dll(stagedDll, out var error))
        {
            throw new InvalidDataException($"暂存 DLL 校验失败：{error}");
        }

        var configPath = Path.Combine(stagedDirectory, "config.ini");
        if (!File.Exists(configPath)) throw new FileNotFoundException("暂存目录缺少 config.ini。", configPath);
        var config = new IniFile(configPath).ReadAll();
        var declared = config.TryGetValue("General", out var general) ? general.GetValueOrDefault("File") : null;
        if (!string.Equals(Path.GetFileName(declared?.Trim()), item.DllFileName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("config.ini 的 General/File 未能指向主 DLL。");
        }
    }

    private static string? DetectGameVersionRule(string dllPath)
    {
        try
        {
            var info = new FileInfo(dllPath);
            if (info.Length <= 0 || info.Length > MaxVersionScanBytes) return null;
            var ascii = Encoding.ASCII.GetString(File.ReadAllBytes(dllPath));
            var match = GameVersionMarker.Match(ascii);
            return match.Success ? $"{match.Groups["version"].Value}.*" : null;
        }
        catch (Exception ex)
        {
            DebugLog.Info("FufuMigrationService", $"Version marker scan failed for '{dllPath}': {ex.Message}");
            return null;
        }
    }

    private static bool IsGenericFpsPlugin(string folder, string dllPath) =>
        folder.Equals("FPS", StringComparison.OrdinalIgnoreCase) ||
        Path.GetFileName(dllPath).Equals("FPS.dll", StringComparison.OrdinalIgnoreCase);

    private static string? GetMinorVersionRule(string? gameVersion)
    {
        if (string.IsNullOrWhiteSpace(gameVersion)) return null;
        var match = Regex.Match(gameVersion, @"(?<major>\d+)\.(?<minor>\d+)");
        return match.Success ? $"{match.Groups["major"].Value}.{match.Groups["minor"].Value}.*" : null;
    }

    private static bool IsFufuLoader(string path, out string error)
    {
        if (!PortableExecutableInspector.IsX64Dll(path, out error)) return false;
        try
        {
            var bytes = File.ReadAllBytes(path);
            var ascii = Encoding.ASCII.GetString(bytes);
            foreach (var marker in new[] { "LaunchGameAndInject", "GetDefaultDllPath", "ValidateGamePath" })
            {
                if (!ascii.Contains(marker, StringComparison.Ordinal))
                {
                    error = "缺少 Fufu Launcher.dll 预期导出标记。";
                    return false;
                }
            }

            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static FufuMigrationAction ActionForSingleFile(string source, string target, string sourceHash)
    {
        if (!File.Exists(target)) return FufuMigrationAction.Install;
        return string.Equals(HashFile(target), sourceHash, StringComparison.OrdinalIgnoreCase)
            ? FufuMigrationAction.SkipSame
            : FufuMigrationAction.Update;
    }

    private static IEnumerable<string> EnumerateMigratableFiles(string directory) =>
        Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(path => !IsReparsePoint(path))
            .Where(path => !ShouldSkipForMigration(path))
            .Where(path => !IsInsideSkippedDirectory(directory, path));

    private static IEnumerable<string> EnumerateFiles(string directory) =>
        Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(path => !IsReparsePoint(path))
            .Where(path => !ShouldSkipForMigration(path));

    private static int CountPendingPresetFiles(string sourceDirectory, string targetRoot)
    {
        try
        {
            var count = 0;
            foreach (var sourceFile in EnumerateMigratableFiles(sourceDirectory))
            {
                var relative = MapPresetRelativePath(Path.GetRelativePath(sourceDirectory, sourceFile));
                var targetFile = Path.Combine(targetRoot, relative);
                if (!File.Exists(targetFile) ||
                    !string.Equals(HashFile(sourceFile), HashFile(targetFile),
                        StringComparison.OrdinalIgnoreCase))
                {
                    count++;
                }
            }

            return count;
        }
        catch (Exception ex)
        {
            DebugLog.Info("FufuMigrationService",
                $"Failed to compare presets in '{sourceDirectory}': {ex.Message}");
            return 0;
        }
    }

    private static bool ShouldSkipForMigration(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".log", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".tmp", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".pid", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".bak", StringComparison.OrdinalIgnoreCase) ||
               Path.GetFileName(path).Equals("offsets.txt", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsInsideSkippedDirectory(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        var first = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar,
            StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.Equals(first, ".git", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(first, "Presets", StringComparison.OrdinalIgnoreCase);
    }

    private static void CopyDirectory(string source, string destination, bool skipLogs)
    {
        source = Path.GetFullPath(source);
        destination = Path.GetFullPath(destination);
        if (!Directory.Exists(source)) return;
        Directory.CreateDirectory(destination);

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.TopDirectoryOnly))
        {
            if (IsReparsePoint(file)) continue;
            if (skipLogs && ShouldSkipForMigration(file)) continue;
            var target = Path.Combine(destination, Path.GetFileName(file));
            File.Copy(file, target, true);
            try
            {
                File.SetAttributes(target, File.GetAttributes(target) & ~FileAttributes.ReadOnly);
            }
            catch (Exception)
            {
            }
        }

        foreach (var child in Directory.EnumerateDirectories(source, "*", SearchOption.TopDirectoryOnly))
        {
            if (IsReparsePoint(child)) continue;
            CopyDirectory(child, Path.Combine(destination, Path.GetFileName(child)), skipLogs);
        }
    }

    private static void MoveDirectory(string source, string destination)
    {
        if (Directory.Exists(destination))
        {
            throw new IOException($"目标目录已存在：{destination}");
        }

        Directory.Move(source, destination);
    }

    private static void ClearReadOnlyAttributes(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            try
            {
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
            }
            catch (Exception)
            {
            }
        }
    }

    private static string HashFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string NormalizeExistingDirectory(string? path, string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            throw new IOException(errorMessage);
        }

        var full = Path.GetFullPath(path);
        if (!Directory.Exists(full)) throw new IOException(errorMessage);
        return Path.TrimEndingDirectorySeparator(full);
    }

    private static string NormalizeDirectoryPath(string? path, string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            throw new IOException(errorMessage);
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static bool IsSameOrUnder(string path, string parent)
    {
        if (string.Equals(path, parent, StringComparison.OrdinalIgnoreCase)) return true;
        return path.StartsWith(Path.TrimEndingDirectorySeparator(parent) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
    }
}
