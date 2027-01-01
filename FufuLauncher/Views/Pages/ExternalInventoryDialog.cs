using System.Text;
using FufuLauncher.Helpers;
using FufuLauncher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FufuLauncher.Views;

public sealed partial class PluginPage
{
    private async void OnInventoryClick(object sender, RoutedEventArgs e)
    {
        var migrated = await FufuMigrationDialog.OpenAsync(XamlRoot);
        if (migrated) ViewModel.LoadPlugins();
    }
}

public sealed partial class PluginSettingsPage
{
    private async void RefreshExternalSummary()
    {
        try
        {
            var root = FufuMigrationService.FindDefaultRoot();
            ExternalSummary.Text = await Task.Run(() => FufuMigrationDialog.BuildQuickSummary(root));
        }
        catch (Exception ex)
        {
            ExternalSummary.Text = ex.Message;
        }
    }

    private async void OnInventoryClick(object sender, RoutedEventArgs e)
    {
        await FufuMigrationDialog.OpenAsync(XamlRoot);
        RefreshExternalSummary();
    }
}

internal static class FufuMigrationDialog
{
    internal static async Task<bool> OpenAsync(XamlRoot root)
    {
        var path = new TextBox
        {
            Header = "FufuLauncher 根目录（包含 Plugins 子目录）",
            Text = FufuMigrationService.FindDefaultRoot(),
            PlaceholderText = @"E:\Game\Fufu\FufuLauncher"
        };
        var browse = new Button { Content = "选择目录…" };
        var scan = new Button { Content = "扫描并比较" };
        var includeLoader = new CheckBox
        {
            Content = "迁移 Launcher.dll 原生注入器（当前进程已加载时会保留待替换文件）",
            IsChecked = true
        };
        var includePresets = new CheckBox
        {
            Content = "迁移 Fufu 插件预设与激活状态",
            IsChecked = true
        };
        var report = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Text = "正在检测 FufuLauncher…"
        };

        var pathRow = new Grid { ColumnSpacing = 8 };
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(path, 0);
        Grid.SetColumn(browse, 1);
        pathRow.Children.Add(path);
        pathRow.Children.Add(browse);

        var panel = new StackPanel { Spacing = 12, MinWidth = 620 };
        panel.Children.Add(new TextBlock
        {
            Text = "只读取 FufuLauncher 的 Plugins、预设和可选 Launcher.dll，不读取账号或登录配置。" +
                   "迁移只覆盖本启动器 Plugins 下的同名插件；旧文件会先备份。",
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(pathRow);
        panel.Children.Add(scan);
        panel.Children.Add(includeLoader);
        panel.Children.Add(includePresets);
        panel.Children.Add(new ScrollViewer { Content = report, MaxHeight = 300 });

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "从 FufuLauncher 迁移插件",
            Content = panel,
            PrimaryButtonText = "开始迁移",
            SecondaryButtonText = "保存目录",
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false
        };

        FufuMigrationInspection? inspection = null;
        var completed = false;
        var migrated = false;
        var busy = false;

        void SetBusy(bool value)
        {
            busy = value;
            path.IsEnabled = !value && !completed;
            browse.IsEnabled = !value && !completed;
            scan.IsEnabled = !value && !completed;
            includeLoader.IsEnabled = !value && !completed;
            includePresets.IsEnabled = !value && !completed;
            dialog.IsPrimaryButtonEnabled = !value;
            dialog.IsSecondaryButtonEnabled = !value;
        }

        async Task<bool> ScanAsync()
        {
            if (busy) return false;
            var input = path.Text.Trim().Trim('"');
            SetBusy(true);
            dialog.IsPrimaryButtonEnabled = false;
            report.Text = "正在扫描插件、预设与注入器…";
            try
            {
                inspection = await Task.Run(() => FufuMigrationService.InspectCore(input,
                    AppContext.BaseDirectory, AppPaths.PluginPresetsDir,
                    PluginGameVersionGuard.ResolveInstalledGameVersion()));
                report.Text = inspection.Summary + "\n\n" +
                              (inspection.CanMigrate
                                  ? $"可迁移：{inspection.PendingPluginCount} 个插件，{inspection.PresetFileCount} 个预置文件。"
                                  : "没有需要迁移或更新的文件。");
                dialog.IsPrimaryButtonEnabled = inspection.CanMigrate;
                if (completed) dialog.IsPrimaryButtonEnabled = true;
                return true;
            }
            catch (Exception ex)
            {
                inspection = null;
                report.Text = ex.Message;
                dialog.IsPrimaryButtonEnabled = false;
                return false;
            }
            finally
            {
                busy = false;
                path.IsEnabled = !completed;
                browse.IsEnabled = !completed;
                scan.IsEnabled = !completed;
                includeLoader.IsEnabled = !completed;
                includePresets.IsEnabled = !completed;
                dialog.IsSecondaryButtonEnabled = true;
            }
        }

        scan.Click += async (_, _) => await ScanAsync();
        browse.Click += async (_, _) =>
        {
            try
            {
                var picked = await App.GetService<IFilePickerService>().PickFolderAsync();
                if (!string.IsNullOrWhiteSpace(picked))
                {
                    path.Text = picked;
                    await ScanAsync();
                }
            }
            catch (Exception ex)
            {
                report.Text = ex.Message;
            }
        };
        path.TextChanged += (_, _) =>
        {
            if (busy || completed) return;
            inspection = null;
            dialog.IsPrimaryButtonEnabled = false;
            report.Text = "路径已修改，请重新点击“扫描并比较”。";
        };

        dialog.SecondaryButtonClick += (_, args) =>
        {
            var input = path.Text.Trim().Trim('"');
            if (!Directory.Exists(input))
            {
                args.Cancel = true;
                report.Text = "请选择一个存在的本机目录。";
                return;
            }

            FufuMigrationService.SavePreference(input);
        };

        dialog.PrimaryButtonClick += async (_, args) =>
        {
            if (completed) return;

            args.Cancel = true;
            if (busy) return;
            if (inspection == null && !await ScanAsync())
            {
                return;
            }

            if (inspection == null || !inspection.CanMigrate)
            {
                report.Text = "当前没有可迁移的内容。";
                return;
            }

            var current = inspection;
            SetBusy(true);
            report.Text = "正在迁移，请勿关闭启动器…";
            try
            {
                var result = await Task.Run(() => FufuMigrationService.MigrateCore(current, AppPaths.DataDir,
                    includeLoader.IsChecked == true, includePresets.IsChecked == true));
                var builder = new StringBuilder();
                builder.AppendLine(result.Message);
                builder.AppendLine($"插件：{result.MigratedItems.Count} 个" +
                                   (result.PresetFilesCopied > 0 ? $"，预置 {result.PresetFilesCopied} 个" : string.Empty) +
                                   (result.LoaderCopied ? "，原生注入器 1 个" : string.Empty));
                if (result.MigratedItems.Count > 0)
                {
                    builder.AppendLine("已迁移：" + string.Join("、", result.MigratedItems.Select(item => item.DisplayName)));
                }

                if (result.Errors.Count > 0)
                {
                    builder.AppendLine();
                    builder.AppendLine("失败项：");
                    foreach (var error in result.Errors) builder.AppendLine("· " + error);
                }

                if (result.Warnings.Count > 0)
                {
                    builder.AppendLine();
                    builder.AppendLine("注意：");
                    foreach (var warning in result.Warnings) builder.AppendLine("· " + warning);
                }

                builder.AppendLine();
                builder.AppendLine($"备份：{result.BackupDirectory}");
                builder.AppendLine($"报告：{result.ReportPath}");
                report.Text = builder.ToString().TrimEnd();
                migrated = true;
                completed = result.Success;
                dialog.PrimaryButtonText = completed ? "完成" : "重试";
                dialog.IsPrimaryButtonEnabled = true;
            }
            catch (Exception ex)
            {
                report.Text = "迁移失败：" + ex.Message;
                dialog.PrimaryButtonText = "重试";
                dialog.IsPrimaryButtonEnabled = true;
                completed = false;
            }
            finally
            {
                busy = false;
                path.IsEnabled = !completed;
                browse.IsEnabled = !completed;
                scan.IsEnabled = !completed;
                includeLoader.IsEnabled = !completed;
                includePresets.IsEnabled = !completed;
                dialog.IsSecondaryButtonEnabled = !completed;
            }
        };

        dialog.Opened += async (_, _) => await ScanAsync();
        try
        {
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            DebugLog.Info("FufuMigrationDialog", $"Dialog failed: {ex.Message}");
        }

        return migrated;
    }

    internal static string BuildQuickSummary(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return "尚未检测到 FufuLauncher。点击“从 Fufu 迁移”设置目录。";
        }

        var inspection = FufuMigrationService.InspectCore(root, AppContext.BaseDirectory,
            AppPaths.PluginPresetsDir, PluginGameVersionGuard.ResolveInstalledGameVersion());
        var pending = inspection.PendingPluginCount;
        var loader = inspection.LoaderPresent
            ? $"注入器 {FufuMigrationService.GetActionText(inspection.LoaderAction)}"
            : "无原生注入器（使用内置受管注入）";
        return pending > 0
            ? $"检测到 {pending} 个待迁移/更新插件 · {loader} · {inspection.PresetFileCount} 个预置文件"
            : $"已与 Fufu 插件目录一致 · {loader}";
    }
}
