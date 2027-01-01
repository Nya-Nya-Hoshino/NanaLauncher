/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using NanaLauncher.Helpers;
using NanaLauncher.Models;
using NanaLauncher.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace NanaLauncher.ViewModels;

public partial class PluginStoreViewModel
{
    #region Shared UI Dialogs

    private static Task<string?> ShowGeetestCaptchaAsync(string verifyUrl) =>
        PluginCaptchaDialog.ShowAsync(verifyUrl);

    private static async Task ShowMinVersionWarningAsync(PluginStoreItem item)
    {
        if (App.MainWindow?.DispatcherQueue is not { } dispatcherQueue)
        {
            DebugLog.Info("PluginStoreViewModel.Dialogs",
                "[PluginStoreVM] Cannot show version warning: MainWindow or DispatcherQueue is null");
            return;
        }

        dispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                if (App.MainWindow?.Content?.XamlRoot is not { } xamlRoot)
                {
                    DebugLog.Info("PluginStoreViewModel.Dialogs",
                        "[PluginStoreVM] Cannot show version warning: XamlRoot is null");
                    return;
                }

                var dialog = new ContentDialog
                {
                    Title = "PluginStore_VersionTooLowTitle".GetLocalized(),
                    Content = string.Format("PluginStore_VersionTooLowMessage_Format".GetLocalized(), item.Name,
                        item.MinAppVersion, CurrentAppVersion),
                    CloseButtonText = "Common_GotIt".GetLocalized(),
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = xamlRoot
                };
                await dialog.ShowAsync();
            }
            catch (Exception ex)
            {
                DebugLog.Info("PluginStoreViewModel.Dialogs", $"[PluginStoreVM] Error showing version warning: {ex}");
            }
        });
    }

    private static Task ShowGameVersionWarningAsync(PluginStoreItem item, string gameVersion)
    {
        if (App.MainWindow?.DispatcherQueue is not { } dispatcherQueue)
        {
            DebugLog.Info("PluginStoreViewModel.Dialogs",
                "[PluginStoreVM] Cannot show game version warning: MainWindow or DispatcherQueue is null");
            return Task.CompletedTask;
        }

        dispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                if (App.MainWindow?.Content?.XamlRoot is not { } xamlRoot) return;
                var installed = string.IsNullOrWhiteSpace(gameVersion) ? "未检测到" : gameVersion;
                var dialog = new ContentDialog
                {
                    Title = "插件与当前游戏版本不匹配",
                    Content = $"{item.Name} 声明仅支持游戏版本 {item.GameVersionRule}，当前安装的是 {installed}。\n" +
                              "为避免注入后游戏崩溃，本次安装已取消。请等待插件更新，或由维护者验证新版本后更新兼容规则。",
                    CloseButtonText = "知道了",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = xamlRoot
                };
                await dialog.ShowAsync();
            }
            catch (Exception ex)
            {
                DebugLog.Info("PluginStoreViewModel.Dialogs",
                    $"[PluginStoreVM] Error showing game version warning: {ex}");
            }
        });

        return Task.CompletedTask;
    }

    private static async Task<string?> ShowPrivateAccessDialogAsync(PluginStoreItem item)
    {
        var tcs = new TaskCompletionSource<string?>();

        if (App.MainWindow?.DispatcherQueue is not { } dispatcherQueue)
        {
            DebugLog.Info("PluginStoreViewModel.Dialogs",
                "[PluginStoreVM] Cannot show private access dialog: MainWindow or DispatcherQueue is null");
            return null;
        }

        var enqueued = dispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                var inputBox = new TextBox
                {
                    PlaceholderText = "PluginStore_AccessKey".GetLocalized(),
                    Width = 300
                };

                var stackPanel = new StackPanel { Spacing = 12 };
                stackPanel.Children.Add(new TextBlock
                {
                    Text = string.Format("PluginStore_PrivatePluginKeyPrompt_Format".GetLocalized(), item.Name,
                        item.Id),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 8)
                });
                stackPanel.Children.Add(inputBox);

                if (App.MainWindow?.Content?.XamlRoot is not { } xamlRoot)
                {
                    DebugLog.Info("PluginStoreViewModel.Dialogs",
                        "[PluginStoreVM] Cannot show private access dialog: XamlRoot is null");
                    tcs.TrySetResult(null);
                    return;
                }

                var dialog = new ContentDialog
                {
                    Title = "PluginStore_PrivatePluginTitle".GetLocalized(),
                    Content = stackPanel,
                    PrimaryButtonText = "Common_Confirm".GetLocalized(),
                    SecondaryButtonText = "Common_Cancel".GetLocalized(),
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = xamlRoot
                };

                var result = await dialog.ShowAsync();
                if (result == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(inputBox.Text))
                {
                    tcs.TrySetResult(inputBox.Text.Trim());
                }
                else
                {
                    tcs.TrySetResult(null);
                }
            }
            catch (Exception ex)
            {
                DebugLog.Info("PluginStoreViewModel.Dialogs", $"[PluginStoreVM] Error in private access dialog: {ex}");
                tcs.TrySetResult(null);
            }
        });

        if (!enqueued)
        {
            DebugLog.Info("PluginStoreViewModel.Dialogs",
                "[PluginStoreVM] Failed to enqueue private access dialog to DispatcherQueue");
            return null;
        }

        return await tcs.Task;
    }

    #endregion
}