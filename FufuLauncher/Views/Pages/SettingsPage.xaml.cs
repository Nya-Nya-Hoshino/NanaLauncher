/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Diagnostics;
using FufuLauncher.Constants;
using FufuLauncher.Helpers;
using FufuLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FufuLauncher.Views;

public sealed partial class SettingsPage : Page
{
    #region 字段

    private Window _easterEggWindow;

    private bool _cpuUsageWarningToggleLoaded;

    private bool _isNavigatingFromMenu;
    private DispatcherTimer? _navLockTimer;

    private static readonly string[] _sectionTags =
    {
        SettingsSectionIds.Appearance, SettingsSectionIds.HomeCards, SettingsSectionIds.GameAnnouncement,
        SettingsSectionIds.Widgets, SettingsSectionIds.Notes, SettingsSectionIds.HomeText,
        SettingsSectionIds.ImageSource, SettingsSectionIds.Background, SettingsSectionIds.WindowEffects,
        SettingsSectionIds.LaunchConfig, SettingsSectionIds.Screenshots, SettingsSectionIds.QuickFps,
        SettingsSectionIds.Checkin,
        SettingsSectionIds.Language, SettingsSectionIds.WindowBehavior, SettingsSectionIds.Startup,
        SettingsSectionIds.StartupSound, SettingsSectionIds.AdvancedOptions, SettingsSectionIds.StoragePaths,
        SettingsSectionIds.Updates, SettingsSectionIds.About, SettingsSectionIds.SecurityAuth,
        SettingsSectionIds.ServiceStatus, SettingsSectionIds.Mcp
    };

    private readonly List<SettingsSearchResult> _searchIndex = new();
    private FrameworkElement? _highlightedRow;
    private Microsoft.UI.Xaml.Media.Brush? _highlightedRowOriginalBackground;
    private DispatcherTimer? _highlightTimer;

    private bool _isRecordingHotkey;

    #endregion

    #region 初始化与页面生命周期

    public SettingsViewModel ViewModel
    {
        get;
    }

    public SettingsPage()
    {
        ViewModel = App.GetService<SettingsViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
        NanaRepositoryBox.Text = NanaRelease.Repository;
        NanaMirrorBox.Text = NanaRelease.Mirror;
        NanaConnection.SelectedIndex = NanaRelease.Mirror.Length == 0 ? 0 : 1;
        NanaRepositoryStatus.Text = FufuLauncher.Constants.NanaRelease.Configured
            ? "来源 " + FufuLauncher.Constants.NanaRelease.Releases : "未配置更新源";

        ViewModel.SectionLoadCompleted += OnSettingsSectionLoadCompletedAsync;
        RegisterQuickFpsSettingsListener();
    }

    private void SaveNanaRepository(object sender, RoutedEventArgs args)
    {
        if (NanaConnection.SelectedIndex == 1 && string.IsNullOrWhiteSpace(NanaMirrorBox.Text))
        {
            NanaRepositoryStatus.Text = "请填写镜像前缀或切换到 GitHub 直连。";
            return;
        }
        NanaRepositoryStatus.Text = NanaRelease.Save(NanaRepositoryBox.Text, SelectedMirror);
    }

    private string SelectedMirror => NanaConnection.SelectedIndex == 1 ? NanaMirrorBox.Text.Trim() : "";

    private void OnNanaConnectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NanaMirrorBox != null) NanaMirrorBox.IsEnabled = NanaConnection.SelectedIndex == 1;
    }

    private async void TestNanaConnection(object sender, RoutedEventArgs args)
    {
        await ProbeNanaConnectionAsync(false);
    }

    private async void CopyNanaDownload(object sender, RoutedEventArgs args)
    {
        await ProbeNanaConnectionAsync(true);
    }

    private async Task ProbeNanaConnectionAsync(bool copyDownload)
    {
        if (NanaConnection.SelectedIndex == 1 && string.IsNullOrWhiteSpace(NanaMirrorBox.Text))
        {
            NanaRepositoryStatus.Text = "请填写镜像前缀或切换到 GitHub 直连。";
            return;
        }
        NanaProbeButton.IsEnabled = NanaCopyDownloadButton.IsEnabled = false;
        NanaConnection.IsEnabled = NanaRepositoryBox.IsEnabled = NanaMirrorBox.IsEnabled = false;
        NanaRepositoryStatus.Text = "正在读取 GitHub 版本清单…";
        try
        {
            var repo = NanaRepositoryBox.Text.Trim();
            var prefix = SelectedMirror;
            string version = "";
            NanaRepositoryStatus.Text = await NanaRelease.ProbeAsync(repo, prefix, value => version = value);
            if (copyDownload && version.Length != 0)
            {
                var url = NanaRelease.PackageUrl(repo, prefix, version);
                if (url.Length == 0)
                {
                    NanaRepositoryStatus.Text = "版本号与 Windows x64 的发布规则不匹配，请查看 GitHub Releases。";
                    return;
                }
                var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
                data.SetText(url);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
                NanaRepositoryStatus.Text = $"已复制 v{version} 下载链接。请在浏览器打开，用 GitHub 发布页的 SHA-256 核对压缩包。";
            }
        }
        catch (Exception ex)
        {
            DebugLog.Info("SettingsPage", $"GitHub route test: {ex.GetType().Name}");
            NanaRepositoryStatus.Text = "本次操作未完成，请重新测试或打开 GitHub Releases。";
        }
        finally
        {
            NanaProbeButton.IsEnabled = NanaCopyDownloadButton.IsEnabled = true;
            NanaConnection.IsEnabled = NanaRepositoryBox.IsEnabled = true;
            NanaMirrorBox.IsEnabled = NanaConnection.SelectedIndex == 1;
        }
    }

    protected async override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        DebugLog.Info("SettingsPage", "SettingsPage.OnNavigatedTo.Start");

        if (ViewModel != null)
        {
            await ViewModel.ReloadSettingsAsync();
        }

        DebugLog.Info("SettingsPage", "SettingsPage.OnNavigatedTo.End");
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        DebugLog.Info("SettingsPage", "SettingsPage.PageLoaded");
        EntranceStoryboard.Begin();
        UpdateTemporaryDeveloperAuthUi();
        UpdatePluginConfigGuardUi();
        RefreshQuickFpsSettingsUi();

        _isNavigatingFromMenu = true;
        if (SettingsNavigationView.SelectedItem == null)
        {
            SettingsNavigationView.SelectedItem =
                SettingsNavigationView.MenuItems.OfType<NavigationViewItem>().FirstOrDefault();
        }

        _isNavigatingFromMenu = false;
    }

    private async Task OnSettingsSectionLoadCompletedAsync(string sectionId)
    {
        try
        {
            switch (sectionId)
            {
                case SettingsSectionIds.AdvancedOptions:
                    await UpdateDeviceInfoRowVisibilityAsync();
                    break;

                case SettingsSectionIds.QuickFps:
                    RefreshQuickFpsSettingsUi();
                    break;

                case SettingsSectionIds.Updates:
                    await UpdatePredownloadDevVisibilityAsync();
                    break;

                case SettingsSectionIds.SecurityAuth:
                    await RefreshModTrustUiAsync();
                    UpdateTemporaryDeveloperAuthUi();
                    UpdatePluginConfigGuardUi();
                    break;
            }
        }
        catch (Exception ex)
        {
            DebugLog.Info("SettingsPage", $"[SettingsPage] Failed to refresh section {sectionId}: {ex.Message}");
        }
    }

    #endregion

    #region 对话框辅助

    private async Task<ContentDialogResult> ShowSafeDialogAsync(ContentDialog dialog)
    {
        try
        {
            return await dialog.ShowAsync();
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            await Task.Delay(300);
            try
            {
                return await dialog.ShowAsync();
            }
            catch
            {
                return ContentDialogResult.None;
            }
        }
    }

    #endregion
}