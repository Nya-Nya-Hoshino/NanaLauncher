/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using NanaLauncher.Services;
using NanaLauncher.Services.CodeSigning;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using NanaLauncher.Helpers;
using Sentry;

namespace NanaLauncher
{
    public static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length >= 2 &&
                string.Equals(args[0], "--backpack-elevated-inject", StringComparison.OrdinalIgnoreCase))
            {
                InitializeSubprocessLanguage(args);
                Environment.Exit(Services.Backpack.GameLaunchService.RunElevatedInjection(args[1]));
                return;
            }

            if (args.Length >= 2 && string.Equals(args[0], "--yae-inject", StringComparison.OrdinalIgnoreCase))
            {
                InitializeSubprocessLanguage(args);
                Environment.Exit(Services.Yae.YaeAchievementReader.RunElevatedInjection(args[1]));
                return;
            }

            if (args.Length > 0 && string.Equals(args[0], "--fufu-migrate", StringComparison.OrdinalIgnoreCase))
            {
                RunFufuMigrationCli(args);
                return;
            }

            if (TrustCertCli.IsTrustCertCommand(args))
            {
                InitializeSubprocessLanguage(args);
                Environment.Exit(TrustCertCli.Run(StripLanguageArgs(args)));
                return;
            }

            if (TrustCertCli.IsTrustDiagCommand(args))
            {
                InitializeSubprocessLanguage(args);
                Environment.Exit(TrustCertCli.RunDiagnostics(StripLanguageArgs(args)));
                return;
            }


            if (args.Length > 0 && string.Equals(args[0], "--elevated-inject", StringComparison.OrdinalIgnoreCase))
            {
                AppPaths.EnsureDirectories();
                InitializeSubprocessLanguage(args);
                RunElevatedInjection(args);
                return;
            }

            var key = "NanaLauncher";

            if (args.Length > 0 && string.Equals(args[0], "restart", StringComparison.OrdinalIgnoreCase))
            {
                const int maxRetries = 50;
                const int retryDelayMs = 100;
                for (int i = 0; i < maxRetries; i++)
                {
                    var instance = AppInstance.FindOrRegisterForKey(key);
                    if (instance.IsCurrent)
                    {
                        goto startApp;
                    }

                    instance.UnregisterKey();
                    Thread.Sleep(retryDelayMs);
                }
            }

            var mainInstance = AppInstance.FindOrRegisterForKey(key);

            if (!mainInstance.IsCurrent)
            {
                var activationArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
                var task = mainInstance.RedirectActivationToAsync(activationArgs).AsTask();
                task.Wait();
                return;
            }

            startApp:
            Application.Start((p) =>
            {
                var context = new DispatcherQueueSynchronizationContext(
                    DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                new App();
            });
        }

        private static void RunFufuMigrationCli(string[] args)
        {
            var outputFile = string.Empty;
            try
            {
                if (args.Length < 3)
                {
                    throw new ArgumentException(
                        "用法：NanaLauncher.exe --fufu-migrate <Fufu根目录> <目标安装目录> [状态目录] [游戏版本] [结果文件]");
                }

                var source = args[1];
                var target = Path.GetFullPath(args[2]);
                Directory.CreateDirectory(target);
                var state = args.Length > 3 && !string.IsNullOrWhiteSpace(args[3])
                    ? Path.GetFullPath(args[3])
                    : Path.Combine(target, "Data", "FufuMigrationCli");
                var gameVersion = args.Length > 4 && !string.IsNullOrWhiteSpace(args[4])
                    ? args[4]
                    : PluginGameVersionGuard.ResolveInstalledGameVersion();
                outputFile = args.Length > 5 && !string.IsNullOrWhiteSpace(args[5])
                    ? Path.GetFullPath(args[5])
                    : Path.Combine(state, "fufu-migration-cli-result.txt");

                var inspection = FufuMigrationService.InspectCore(source, target,
                    Path.Combine(target, "Data", "PluginPresets"), gameVersion);
                var result = FufuMigrationService.MigrateCore(inspection, state, includeLoader: true,
                    includePresets: true);

                var lines = new List<string>
                {
                    result.Message,
                    $"source={inspection.SourceRoot}",
                    $"target={inspection.TargetBaseDirectory}",
                    $"gameVersion={inspection.GameVersion}",
                    $"migrated={string.Join(",", result.MigratedItems.Select(item => item.FolderName))}",
                    $"loaderCopied={result.LoaderCopied}",
                    $"presetsCopied={result.PresetFilesCopied}",
                    $"backup={result.BackupDirectory}",
                    $"report={result.ReportPath}"
                };
                lines.AddRange(result.Warnings.Select(warning => "warning=" + warning));
                lines.AddRange(result.Errors.Select(error => "error=" + error));
                Directory.CreateDirectory(Path.GetDirectoryName(outputFile)!);
                File.WriteAllText(outputFile, string.Join(Environment.NewLine, lines), new UTF8Encoding(false));
                Environment.Exit(result.Success ? 0 : 1);
            }
            catch (Exception ex)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(outputFile))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(outputFile)!);
                        File.WriteAllText(outputFile, "error=" + ex.Message, new UTF8Encoding(false));
                    }
                }
                catch (Exception)
                {
                }

                Environment.Exit(2);
            }
        }

        private static void RunElevatedInjection(string[] args)
        {
            var exitCode = 1;
            try
            {
                if (args.Length < 2)
                {
                    return;
                }

                var gameExePath = args[1];
                var launcher = new LauncherService();

                string dllPath;
                string commandLineArgs;
                PluginInjectionPlan? injectionPlan = null;
                var separatorIndex = Array.IndexOf(args, "--", 2);
                if (separatorIndex == -1 &&
                    TryParseLegacyElevatedInjection(args, out var legacyDllPath, out var legacyCommandLineArgs))
                {
                    dllPath = string.IsNullOrEmpty(legacyDllPath) ? ResolveInjectDllPath(launcher) : legacyDllPath;
                    commandLineArgs = legacyCommandLineArgs;
                }
                else
                {
                    if (separatorIndex == -1)
                    {
                        return;
                    }

                    foreach (var quarantined in PluginInjectionGuard.QuarantineRootStrayFiles())
                    {
                        DebugLog.Info("Program", $"[Program] Renamed leftover files in plugin root: {quarantined}");
                    }

                    var conflicts = PluginInjectionGuard.FindDuplicateDllNames(PluginConflictSettings.Read());
                    if (conflicts.Count > 0)
                    {
                        MessageBox(IntPtr.Zero,
                            PluginInjectionGuard.BuildConflictReport(conflicts),
                            "PluginDllConflict_Title".GetLocalized(), 0x30);
                        exitCode = 4;
                        return;
                    }

                    injectionPlan = PluginInjectionPlanService.Build(
                        LightweightPluginService.PluginsDir, gameVersion: null,
                        ignoreVersionRestriction: true);
                    if (!injectionPlan.IsValid)
                    {
                        var planError = string.Join("；", injectionPlan.Errors);
                        ElevatedInjectionResultFile.Write(planError);
                        MessageBox(IntPtr.Zero, planError, "Program_ErrorTitle".GetLocalized(), 0x10);
                        exitCode = 5;
                        return;
                    }

                    if (!injectionPlan.HasEntries)
                    {
                        const string noPlugin = "未发现可注入的已启用插件。";
                        ElevatedInjectionResultFile.Write(noPlugin);
                        MessageBox(IntPtr.Zero, noPlugin, "Program_ErrorTitle".GetLocalized(), 0x10);
                        exitCode = 6;
                        return;
                    }

                    foreach (var planEntry in injectionPlan.Entries)
                    {
                        DebugLog.Info("Program",
                            $"[Program] Injection plan: {planEntry.PluginId} -> {planEntry.DllPath}");
                    }

                    dllPath = ResolveInjectDllPath(launcher);
                    if (string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
                    {
                        dllPath = injectionPlan.Entries[0].DllPath;
                    }

                    for (var i = 2; i < separatorIndex; i++)
                    {
                        if (string.Equals(args[i], "--preset", StringComparison.OrdinalIgnoreCase))
                        {
                            if (i + 1 < separatorIndex)
                            {
                                ApplyPreset(args[++i], Path.GetDirectoryName(dllPath) ?? string.Empty);
                            }
                        }
                    }

                    commandLineArgs = string.Join(" ", args
                        .Skip(separatorIndex + 1)
                        .Select(argument => GameLauncherService.QuoteArgument(argument)));
                }

                try
                {
                    var trustGate = new ModTrustGate(new CodeSigningTrustService());
                    var trustedTargets = injectionPlan?.Entries.Select(entry => entry.DllPath).ToList()
                                         ?? new List<string>();
                    if (!string.IsNullOrWhiteSpace(dllPath) && !trustedTargets.Contains(dllPath, StringComparer.OrdinalIgnoreCase))
                    {
                        trustedTargets.Add(dllPath);
                    }

                    foreach (var trustedTarget in trustedTargets)
                    {
                        var decision = trustGate.EvaluateForLoading(trustedTarget);
                        if (decision.Allowed) continue;
                        MessageBox(IntPtr.Zero,
                            string.Format("ModTrust_BlockedMsg".GetLocalized(), decision.Reason),
                            "ModTrust_BlockedTitle".GetLocalized(), 0x30);
                        exitCode = 3;
                        return;
                    }
                }
                catch (Exception ex)
                {
                    DebugLog.Info("Program",
                        $"[Program] Pre-injection trust check exception (continuing injection): {ex.Message}");
                }

                int result;
                string errorMessage;
                int pid;
                var preferNative = injectionPlan == null || injectionPlan.NativeScanSafe;
                if (LauncherService.IsLauncherDllLoaded && preferNative)
                {
                    result = launcher.LaunchGameAndInject(gameExePath, dllPath, commandLineArgs, out errorMessage,
                        out pid);
                }
                else
                {
                    if (LauncherService.IsLauncherDllLoaded && injectionPlan is { NativeScanSafe: false })
                    {
                        DebugLog.Info("Program",
                            "[Program] Native helper skipped because some active DLLs are outside the injection plan.");
                    }

                    var managed = PluginInjectionRuntime.LaunchAndInject(gameExePath, commandLineArgs,
                        LightweightPluginService.PluginsDir, gameVersion: null, ignoreVersionRestriction: true);
                    result = managed.Success ? 0 : 2;
                    errorMessage = managed.ErrorMessage;
                    pid = managed.ProcessId;
                    if (managed.Success)
                    {
                        DebugLog.Info("Program",
                            $"[Program] Managed injection complete (PID {pid}): {string.Join(", ", managed.InjectedDlls)}");
                    }
                }
                if (result != 0)
                {
                    var failureMessage =
                        string.Format("Program_InjectionFailed".GetLocalized(), errorMessage, result);
                    ElevatedInjectionResultFile.Write(failureMessage);
                    MessageBox(IntPtr.Zero, failureMessage, "Program_ErrorTitle".GetLocalized(), 0x10);
                }

                exitCode = result == 0 ? 0 : 1;
            }
            catch (Exception ex)
            {
                var exceptionMessage = string.Format("Program_InjectionException".GetLocalized(), ex.Message);
                ElevatedInjectionResultFile.Write(exceptionMessage);
                MessageBox(IntPtr.Zero, exceptionMessage, "Program_ErrorTitle".GetLocalized(), 0x10);
            }
            finally
            {
                Environment.Exit(exitCode);
            }
        }

        private static bool TryParseLegacyElevatedInjection(string[] args, out string dllPath,
            out string commandLineArgs)
        {
            dllPath = string.Empty;
            commandLineArgs = string.Empty;

            if (args.Length != 5 ||
                !int.TryParse(args[3], out _) ||
                (!string.IsNullOrEmpty(args[2]) &&
                 !string.Equals(Path.GetExtension(args[2]), ".dll", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            dllPath = args[2];
            commandLineArgs = args[4];
            return true;
        }

        private static string ResolveInjectDllPath(LauncherService launcher)
        {
            var isLightweightMode = ReadIsLightweightMode();
            return PluginInjectionResolver.ResolvePrimaryDllPath(
                LightweightPluginService.PluginsDir,
                isLightweightMode,
                launcher.GetDefaultDllPath(),
                PluginGameVersionGuard.IsPluginUsable);
        }

        private static bool ReadIsLightweightMode()
        {
            try
            {
                var dbPath = AppPaths.LocalSettingsDb;
                if (!File.Exists(dbPath))
                {
                    return false;
                }

                using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                    new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                    {
                        DataSource = dbPath,
                        Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly
                    }.ToString());
                connection.Open();
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT \"Value\" FROM \"Settings\" WHERE \"Key\" = $key LIMIT 1;";
                cmd.Parameters.AddWithValue("$key", LightweightPluginService.SettingKey);
                if (cmd.ExecuteScalar() is string raw)
                {
                    return PluginInjectionResolver.ParseBoolSetting(raw);
                }
            }
            catch (Exception ex)
            {
                DebugLog.Info("Program", $"[Program] Failed to read lightweight mode setting: {ex.Message}");
            }

            return false;
        }

        private static void ApplyPreset(string presetId, string pluginDirectory)
        {
            var fallbackPresetsRoot = Path.Combine(AppPaths.RootDir, "Data", "PluginPresets");
            var result = PluginInjectionResolver.TryApplyPreset(
                presetId,
                pluginDirectory,
                LightweightPluginService.PluginsDir,
                AppPaths.PluginPresetsDir,
                fallbackPresetsRoot,
                (iniPath, dict) =>
                {
                    var iniFile = new IniFile(iniPath);
                    iniFile.UpdateMultiple(dict);
                });

            if (!result.Applied)
            {
                DebugLog.Info("Program", $"[Program] Preset '{presetId}' was not applied: {result.Reason}");
            }
        }

        private static void InitializeSubprocessLanguage(string[] args)
        {
            try
            {
                for (var i = 0; i < args.Length - 1; i++)
                {
                    if (string.Equals(args[i], "--lang", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(args[i + 1]))
                    {
                        var candidate = args[i + 1].Trim();
                        if (candidate.Length >= 2)
                        {
                            ResourceExtensions.SetLanguage(candidate);
                            return;
                        }
                    }
                }

                var language = ViewModels.AppLanguage.Default;
                var dbPath = AppPaths.LocalSettingsDb;
                if (File.Exists(dbPath))
                {
                    using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                        new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                        {
                            DataSource = dbPath,
                            Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly
                        }.ToString());
                    connection.Open();
                    using var cmd = connection.CreateCommand();
                    cmd.CommandText = "SELECT \"Value\" FROM \"Settings\" WHERE \"Key\" = 'AppLanguage' LIMIT 1;";
                    if (cmd.ExecuteScalar() is string raw)
                    {
                        var trimmed = raw.Trim().Trim('"');
                        if (int.TryParse(trimmed, out var code))
                        {
                            language = (ViewModels.AppLanguage)code;
                        }
                    }
                }

                var culture = LanguagePreferenceResolver.Resolve(
                    language,
                    Windows.System.UserProfile.GlobalizationPreferences.Languages);
                ResourceExtensions.SetLanguage(culture);
            }
            catch
            {
            }
        }

        private static string[] StripLanguageArgs(string[] args)
        {
            var filtered = new List<string>(args.Length);
            for (var i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--lang", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 < args.Length) i++;
                    continue;
                }
                filtered.Add(args[i]);
            }
            return filtered.ToArray();
        }
    }
}