using NanaLauncher.Helpers;

namespace NanaLauncher.Services;

public sealed record PluginInjectionPlanEntry(
    string PluginId,
    string DisplayName,
    string DllPath,
    string? ConfigPath,
    string? GameVersionRule);

public sealed record PluginInjectionPlan(
    IReadOnlyList<PluginInjectionPlanEntry> Entries,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string>? UnplannedDlls = null)
{
    public bool HasEntries => Entries.Count > 0;

    public bool IsValid => Errors.Count == 0;

    /// <summary>
    /// The legacy Fufu native helper walks the whole Plugins tree recursively. Only use it when
    /// every active DLL below that tree is represented by this plan.
    /// </summary>
    public bool NativeScanSafe => UnplannedDlls is { Count: 0 } && Errors.Count == 0;
}

/// <summary>
/// Resolves every active plugin DLL that should be injected into a game process.
/// Compatibility, multi-DLL ambiguity and PE validity are checked before the elevated process is created.
/// </summary>
public static class PluginInjectionPlanService
{
    public static PluginInjectionPlan Build(string pluginsDirectory, string? gameVersion,
        bool ignoreVersionRestriction = false)
    {
        var entries = new List<PluginInjectionPlanEntry>();
        var warnings = new List<string>();
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(pluginsDirectory) || !Directory.Exists(pluginsDirectory))
        {
            warnings.Add("插件目录不存在。");
            return new PluginInjectionPlan(entries, warnings, errors, Array.Empty<string>());
        }

        var seenDllNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in Directory.EnumerateDirectories(pluginsDirectory)
                     .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var folder = Path.GetFileName(directory);
            if (folder.Equals("Presets", StringComparison.OrdinalIgnoreCase) ||
                folder.StartsWith('.') || IsReparsePoint(directory))
            {
                continue;
            }

            var configPath = PluginGameVersionGuard.ResolveConfigPath(directory);
            Dictionary<string, string>? general = null;
            if (configPath != null)
            {
                try
                {
                    var sections = new IniFile(configPath).ReadAll();
                    sections.TryGetValue("General", out general);
                }
                catch (Exception ex)
                {
                    warnings.Add($"{folder}：读取 config.ini 失败：{ex.Message}");
                }
            }

            var activeDlls = EnumerateTopLevelDlls(directory, disabled: false);
            var disabledDlls = EnumerateTopLevelDlls(directory, disabled: true);
            var declared = general?.GetValueOrDefault("File")?.Trim();
            var active = ResolveActiveDll(declared, activeDlls, disabledDlls, out var reason);
            if (active == null)
            {
                if (!string.IsNullOrEmpty(reason)) warnings.Add($"{folder}：{reason}");
                continue;
            }

            if (!PortableExecutableInspector.IsX64Dll(active, out var dllError))
            {
                errors.Add($"{folder}：{Path.GetFileName(active)} 不可注入：{dllError}");
                continue;
            }

            var rule = configPath != null ? PluginGameVersionGuard.ReadSupportRule(configPath) : null;
            if (!ignoreVersionRestriction && !string.IsNullOrWhiteSpace(rule))
            {
                var status = PluginGameVersionGuard.Evaluate(rule, gameVersion);
                if (status.IsBlocked)
                {
                    warnings.Add($"{folder}：声明支持 {rule}，当前游戏 {gameVersion ?? "未知"}，跳过注入。");
                    continue;
                }
            }

            var dllName = Path.GetFileName(active);
            if (seenDllNames.TryGetValue(dllName, out var existingFolder))
            {
                errors.Add($"{folder}：注入 DLL 名称 {dllName} 与 {existingFolder} 冲突。");
                continue;
            }

            seenDllNames[dllName] = folder;
            var displayName = string.IsNullOrWhiteSpace(general?.GetValueOrDefault("Name"))
                ? folder
                : general!["Name"].Trim();
            entries.Add(new PluginInjectionPlanEntry(folder, displayName, active, configPath, rule));
        }

        var planned = entries.Select(entry => Path.GetFullPath(entry.DllPath))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unplanned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var dll in Directory.EnumerateFiles(pluginsDirectory, "*.dll", SearchOption.AllDirectories)
                         .Where(path => !IsReparsePoint(path)))
            {
                var full = Path.GetFullPath(dll);
                if (!planned.Contains(full)) unplanned.Add(full);
            }
        }
        catch (Exception ex)
        {
            errors.Add("无法核对插件目录的完整 DLL 集合：" + ex.Message);
        }

        return new PluginInjectionPlan(entries, warnings, errors, unplanned.ToList());
    }

    private static string? ResolveActiveDll(string? declaredName, IReadOnlyList<string> activeDlls,
        IReadOnlyList<string> disabledDlls, out string reason)
    {
        reason = string.Empty;
        if (!string.IsNullOrWhiteSpace(declaredName))
        {
            var declared = Path.GetFileName(declaredName);
            var active = activeDlls.FirstOrDefault(path =>
                string.Equals(Path.GetFileName(path), declared, StringComparison.OrdinalIgnoreCase));
            if (active != null) return active;

            var disabled = disabledDlls.Any(path =>
                string.Equals(Path.GetFileName(path), declared + ".disabled", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFileName(path), Path.GetFileNameWithoutExtension(declared) + ".disabled",
                    StringComparison.OrdinalIgnoreCase));
            if (disabled)
            {
                reason = "插件已禁用。";
                return null;
            }
        }

        if (activeDlls.Count == 1) return activeDlls[0];
        if (activeDlls.Count > 1)
        {
            reason = "目录内有多个 DLL 且配置未声明 File，无法安全选择注入目标。";
            return null;
        }

        if (disabledDlls.Count > 0)
        {
            reason = "插件已禁用。";
        }
        else
        {
            reason = "未发现可注入 DLL。";
        }

        return null;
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
            DebugLog.Info("PluginInjectionPlanService",
                $"Failed to enumerate DLLs in '{directory}': {ex.Message}");
            return new List<string>();
        }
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
}
