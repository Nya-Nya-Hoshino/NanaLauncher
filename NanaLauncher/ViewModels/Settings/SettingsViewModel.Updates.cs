/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Diagnostics;
using NanaLauncher.Helpers;
using NanaLauncher.Services.PluginMirror;

namespace NanaLauncher.ViewModels;

public partial class SettingsViewModel
{
    #region 更新与公告

    partial void OnIsUseThirdPartyCDNEnabledChanged(bool value)
    {
        if (_isInitializing) return;
        _ = _localSettingsService.SaveSettingAsync("IsUseThirdPartyCDNEnabled", value);
    }

    partial void OnIsPreviewUpdateAnnouncementEnabledChanged(bool value)
    {
        if (_isInitializing) return;
        _ = _localSettingsService.SaveSettingAsync("IsPreviewUpdateAnnouncementEnabled", value);
    }

    partial void OnIsPluginMirrorAccelerationEnabledChanged(bool value)
    {
        if (_isInitializing) return;
        _ = _localSettingsService.SaveSettingAsync(PluginMirrorDownloadService.SettingKey, value);
    }

    private void CheckUpdate()
    {
        LaunchUpdater();
    }

    private void CheckPreviewUpdate()
    {
        LaunchUpdater(isPreview: true);
    }

    private void CheckRollback()
    {
        LaunchUpdater(rollback: true);
    }

    private void LaunchUpdater(bool isPreview = false, bool rollback = false)
    {
        NanaLauncher.Constants.NanaRelease.Open(rollback || isPreview);
    }

    private static string GetVersionDescription()
    {
        return $"NanaLauncher Beta - {AppVersionHelper.FullVersion}";
    }

    #endregion
}