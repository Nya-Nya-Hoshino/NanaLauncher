using NanaLauncher.Helpers;
using NanaLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace NanaLauncher.Views.Controls;

public sealed partial class QuickFpsConfigurationPanel : UserControl
{
    public QuickFpsConfigurationViewModel ViewModel
    {
        get;
    }

    public QuickFpsConfigurationPanel()
    {
        ViewModel = App.GetService<QuickFpsConfigurationViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }

    public void Load() => ViewModel.Load();

    private void OnRestartAsAdminClick(object sender, RoutedEventArgs e)
    {
        AppRestartHelper.TryRestart(asAdministrator: true);
    }
}