/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using NanaLauncher.Helpers;
using NanaLauncher.Models;
using NanaLauncher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace NanaLauncher.Views;

public sealed partial class SettingsPage
{
    #region 开发者认证

    private bool _isSyncingTemporaryDevAuth;

    private void UpdateTemporaryDeveloperAuthUi()
    {
        if (TemporaryDeveloperAuthToggle == null) return;

        var authService = App.GetService<DeveloperAuthorizationService>();
        if (authService != null)
        {
            _isSyncingTemporaryDevAuth = true;
            try
            {
                TemporaryDeveloperAuthToggle.IsOn = authService.IsTemporaryAuthorized;
            }
            finally
            {
                _isSyncingTemporaryDevAuth = false;
            }
        }
    }

    private async void OnTemporaryDeveloperAuthToggled(object sender, RoutedEventArgs e)
    {
        if (_isSyncingTemporaryDevAuth || sender is not ToggleSwitch toggle) return;

        var authService = App.GetService<DeveloperAuthorizationService>();
        if (authService != null)
        {
            authService.IsTemporaryAuthorized = toggle.IsOn;
        }

        await UpdateDeviceInfoRowVisibilityAsync();
        await UpdatePredownloadDevVisibilityAsync();
    }

    #endregion
}