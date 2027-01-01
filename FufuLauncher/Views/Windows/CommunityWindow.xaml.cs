/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using FufuLauncher.Helpers;

namespace FufuLauncher.Views;

public sealed partial class CommunityWindow : Window
{
    public CommunityWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        SetTitleBar(AppTitleBar);

        WindowManagerHelper.ResizeWithDpi(AppWindow, this, 1200, 800);
        WindowManagerHelper.CenterWindowOnScreen(AppWindow, 1200, 800);
    }

    private void CommunityWebView_NavigationStarting(WebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        LoadingBar.Visibility = Visibility.Visible;
    }

    private void CommunityWebView_NavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        LoadingBar.Visibility = Visibility.Collapsed;
        UpdateNavigationState();
    }

    private void UpdateNavigationState()
    {
        var coreWebView = CommunityWebView.CoreWebView2;
        BackButton.IsEnabled = coreWebView != null && coreWebView.CanGoBack;
        ForwardButton.IsEnabled = coreWebView != null && coreWebView.CanGoForward;
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (CommunityWebView.CanGoBack)
        {
            CommunityWebView.GoBack();
        }
    }

    private void ForwardButton_Click(object sender, RoutedEventArgs e)
    {
        if (CommunityWebView.CanGoForward)
        {
            CommunityWebView.GoForward();
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (CommunityWebView.CoreWebView2 == null)
        {
            await CommunityWebView.EnsureCoreWebView2Async();
        }

        CommunityWebView.Reload();
    }
}