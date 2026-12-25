/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FufuLauncher.Constants;
using FufuLauncher.Contracts.Services;
using FufuLauncher.Helpers;
using FufuLauncher.Services;
using Microsoft.UI.Xaml;
using System.Text;
using System.Diagnostics;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace FufuLauncher.ViewModels
{
    public partial class AgreementViewModel : ObservableObject
    {
        private readonly ILocalSettingsService _localSettingsService;
        private CancellationTokenSource? _agreementTranslationCts;
        public AgreementDocument Agreement { get; } = new();

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(AgreementVisibility))]
        [NotifyPropertyChangedFor(nameof(IconCheckVisibility))]
        [NotifyPropertyChangedFor(nameof(DataDirVisibility))]
        [NotifyPropertyChangedFor(nameof(CompleteVisibility))]
        private bool _isIconCheckMode;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(AgreementVisibility))]
        [NotifyPropertyChangedFor(nameof(IconCheckVisibility))]
        [NotifyPropertyChangedFor(nameof(DataDirVisibility))]
        [NotifyPropertyChangedFor(nameof(TrustVisibility))]
        [NotifyPropertyChangedFor(nameof(CompleteVisibility))]
        private bool _isDataDirMode;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(AgreementVisibility))]
        [NotifyPropertyChangedFor(nameof(IconCheckVisibility))]
        [NotifyPropertyChangedFor(nameof(DataDirVisibility))]
        [NotifyPropertyChangedFor(nameof(TrustVisibility))]
        [NotifyPropertyChangedFor(nameof(CompleteVisibility))]
        private bool _isTrustMode;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(AgreementVisibility))]
        [NotifyPropertyChangedFor(nameof(IconCheckVisibility))]
        [NotifyPropertyChangedFor(nameof(DataDirVisibility))]
        [NotifyPropertyChangedFor(nameof(TrustVisibility))]
        [NotifyPropertyChangedFor(nameof(CompleteVisibility))]
        private bool _isCompleteMode;

        [ObservableProperty] private string _dataPath = Helpers.AppPaths.DataDir;

        [ObservableProperty] private string _cachePath = Helpers.AppPaths.CacheDir;

        [ObservableProperty] private bool _isTelemetryEnabled;

        public Visibility AgreementVisibility =>
            (!IsIconCheckMode && !IsDataDirMode && !IsTrustMode && !IsCompleteMode)
                ? Visibility.Visible
                : Visibility.Collapsed;

        public Visibility IconCheckVisibility =>
            (IsIconCheckMode && !IsDataDirMode && !IsTrustMode && !IsCompleteMode)
                ? Visibility.Visible
                : Visibility.Collapsed;

        public Visibility DataDirVisibility =>
            (IsDataDirMode && !IsTrustMode && !IsCompleteMode) ? Visibility.Visible : Visibility.Collapsed;

        public Visibility TrustVisibility =>
            (IsTrustMode && !IsCompleteMode) ? Visibility.Visible : Visibility.Collapsed;

        public Visibility CompleteVisibility => IsCompleteMode ? Visibility.Visible : Visibility.Collapsed;

        public Visibility HintVisibility =>
            (Agreement.HasRead || HasAgreementLoadFailed || IsAgreementLoading)
                ? Visibility.Collapsed
                : Visibility.Visible;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LoadingVisibility))]
        [NotifyPropertyChangedFor(nameof(HintVisibility))]
        private bool _isAgreementLoading;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(AgreementErrorVisibility))]
        [NotifyPropertyChangedFor(nameof(HintVisibility))]
        [NotifyPropertyChangedFor(nameof(SkipHintVisibility))]
        [NotifyPropertyChangedFor(nameof(CanAcceptAgreement))]
        private bool _hasAgreementLoadFailed;

        public Visibility LoadingVisibility => IsAgreementLoading ? Visibility.Visible : Visibility.Collapsed;

        public Visibility AgreementErrorVisibility =>
            HasAgreementLoadFailed ? Visibility.Visible : Visibility.Collapsed;

        public Visibility SkipHintVisibility =>
            HasAgreementLoadFailed ? Visibility.Visible : Visibility.Collapsed;

        public bool CanAcceptAgreement => Agreement.HasRead || HasAgreementLoadFailed;

        private static bool IsSimplifiedChinese
        {
            get
            {
                var culture = ResourceExtensions.CurrentCulture;
                if (string.IsNullOrWhiteSpace(culture))
                {
                    culture = Windows.System.UserProfile.GlobalizationPreferences.Languages.FirstOrDefault();
                }

                return culture != null && culture.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
            }
        }

        public async Task InitializeAgreementTextAsync()
        {
            if (IsAgreementLoading || Agreement.Text.Length > 0) return;

            Agreement.IsChecked = false;
            IsAgreementLoading = true;
            HasAgreementLoadFailed = false;

            try
            {
                var remoteText = IsSimplifiedChinese
                    ? "纳纳启动器 · Beta 1 使用说明\n\n这是基于 FufuLauncher 的社区分支，独立维护。源码许可及原作者署名见随包附带的 LICENSE。\n\n设置和账号保存在本机。登录、查询角色与签到会直接连接对应游戏或社区服务。更新和公开插件由你指定的 GitHub 仓库提供，请核对来源。\n\n测试版请使用独立目录，保留原有数据备份。"
                    : "NanaLauncher Beta 1 is an independently maintained community fork of FufuLauncher. See LICENSE for credits. Settings and accounts are stored locally. Sign-in and account queries connect to the game services. Updates and public plugins use your configured GitHub repository. Keep your backup before testing.";
                await Task.CompletedTask;

                if (IsUsableAgreement(remoteText))
                {
                    Agreement.ShowOriginal(remoteText);

                    var culture = ResourceExtensions.CurrentCulture;
                    if (LanguagePreferenceResolver.IsVietnamese(culture) &&
                        TranslationService.TryGetTargetLanguage(culture, out var targetLang))
                    {
                        _ = TranslateAgreementInBackgroundAsync(remoteText, targetLang);
                    }
                }
                else
                {
                    HasAgreementLoadFailed = true;
                }
            }
            catch (Exception ex)
            {
                DebugLog.Info("AgreementViewModel", $"[Agreement] Remote agreement fetch failed: {ex.Message}");
                HasAgreementLoadFailed = true;
            }
            finally
            {
                IsAgreementLoading = false;
            }
        }

        private async Task TranslateAgreementInBackgroundAsync(string remoteText, string targetLang)
        {
            _agreementTranslationCts?.Cancel();
            using var translationCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            _agreementTranslationCts = translationCts;

            try
            {
                var (translated, allSucceeded) = await TranslationService.Instance.TryTranslateParagraphAsync(
                    remoteText, $"en|{targetLang}", translationCts.Token);
                if (!translationCts.IsCancellationRequested && allSucceeded)
                {
                    Agreement.TryShowTranslation(remoteText, translated);
                }
            }
            catch
            {
                // Keep already-displayed remoteText on cancellation or translation failure.
            }
            finally
            {
                if (ReferenceEquals(_agreementTranslationCts, translationCts))
                {
                    _agreementTranslationCts = null;
                }
            }
        }

        private static bool IsUsableAgreement(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length < 80) return false;

            var head = text[..Math.Min(200, text.Length)];
            return !head.Contains("<html", StringComparison.OrdinalIgnoreCase) &&
                   !head.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase);
        }



        public IAsyncRelayCommand TroubleshootIconsCommand
        {
            get;
        }

        public IAsyncRelayCommand BrowseDataPathCommand
        {
            get;
        }

        public IAsyncRelayCommand BrowseCachePathCommand
        {
            get;
        }

        [ObservableProperty] [NotifyPropertyChangedFor(nameof(PathErrorVisibility))]
        private string _pathError = string.Empty;

        public Visibility PathErrorVisibility =>
            string.IsNullOrEmpty(PathError) ? Visibility.Collapsed : Visibility.Visible;

        public AgreementViewModel(ILocalSettingsService localSettingsService)
        {
            _localSettingsService = localSettingsService;
            Agreement.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(AgreementDocument.HasRead)) return;
                OnPropertyChanged(nameof(HintVisibility));
                OnPropertyChanged(nameof(CanAcceptAgreement));
            };

            TroubleshootIconsCommand = new AsyncRelayCommand(OnIconsMissingAsync);
            BrowseDataPathCommand = new AsyncRelayCommand(PickDataPathAsync);
            BrowseCachePathCommand = new AsyncRelayCommand(PickCachePathAsync);
        }

        public void EnterIconCheckStep()
        {
            IsIconCheckMode = true;
        }

        public void EnterDataDirStep()
        {
            IsDataDirMode = true;
        }

        public async Task InitTelemetryChoiceAsync()
        {
            IsTelemetryEnabled = false;
            await Task.CompletedTask;
        }

        public async Task<bool> TryPrepareDataDirStepAsync()
        {
            try
            {
                var validationError = Helpers.AppPaths.ValidateCustomPaths(DataPath, CachePath);
                if (validationError != null)
                {
                    PathError = validationError;
                    return false;
                }

                Helpers.AppPaths.SaveCustomPaths(DataPath, CachePath);
                Helpers.AppPaths.FinalizeFirstRun();

                await TelemetryOptIn.SaveUserChoiceAsync(_localSettingsService, false);

                PathError = string.Empty;
                return true;
            }
            catch (Exception ex)
            {
                PathError = string.Format("StoragePath_Error_SaveFailed".GetLocalized(), ex.Message);
                DebugLog.Info("AgreementViewModel", $"[Agreement] TryPrepareDataDirStep failed: {ex}");
                return false;
            }
        }

        public void EnterTrustStep()
        {
            IsTrustMode = true;
        }

        public void EnterCompleteStep()
        {
            IsCompleteMode = true;
        }

        public async Task<bool> SaveAgreementAcceptedAsync()
        {
            try
            {
                if (await _localSettingsService.TrySaveSettingAsync("UserAgreementAccepted", true))
                {
                    return true;
                }

                PathError = string.Format("StoragePath_Error_SaveFailed".GetLocalized(), "UserAgreementAccepted");
                return false;
            }
            catch (Exception ex)
            {
                PathError = string.Format("StoragePath_Error_SaveFailed".GetLocalized(), ex.Message);
                DebugLog.Info("AgreementViewModel", $"[Agreement] SaveAgreementAcceptedAsync failed: {ex}");
                return false;
            }
        }

        public bool TryRestart()
        {
            if (AppRestartHelper.TryRestart())
            {
                return true;
            }

            DebugLog.Info("AgreementViewModel", "[Agreement] Manual restart failed");
            return false;
        }

        private async Task OnIconsMissingAsync()
        {
            var helpUrl = ApiEndpoints.IconTroubleshootUrl;

            if (!string.IsNullOrEmpty(helpUrl) && Uri.TryCreate(helpUrl, UriKind.Absolute, out var uri))
            {
                await Windows.System.Launcher.LaunchUriAsync(uri);
            }
        }

        private async Task PickDataPathAsync()
        {
            var folder = await PickFolderAsync();
            if (folder != null)
            {
                PathError = string.Empty;
                DataPath = folder;
            }
        }

        private async Task PickCachePathAsync()
        {
            var folder = await PickFolderAsync();
            if (folder != null)
            {
                PathError = string.Empty;
                CachePath = folder;
            }
        }

        private static async Task<string?> PickFolderAsync()
            => await FilePickerService.PickFolderAsync(null, PickerLocationId.ComputerFolder);
    }
}