/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanaLauncher.Helpers;
using NanaLauncher.Models;
using NanaLauncher.Services;

namespace NanaLauncher.ViewModels;

public partial class HelpViewModel : ObservableObject
{
    private static string NormalizeMarkdownForWinUi(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        if (text.Length > 0 && text[0] == '\uFEFF')
            text = text[1..];

        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }


    public ObservableCollection<DocCategory> AllCategories
    {
        get;
    } = new();

    public event Action? SidebarTitlesUpdated;
    private DocItem? _currentDocument;

    public ObservableCollection<DocSearchHit> SearchHits
    {
        get;
    } = new();

    public readonly Dictionary<DocItem, string> PreloadedContents = new();

    private static readonly Regex s_whitespaceCollapse = new(@"\s+", RegexOptions.Compiled);

    private string _originalContent = string.Empty;
    private string _translatedContent = string.Empty;
    private CancellationTokenSource? _translationCts;

    [ObservableProperty] private bool _isTranslating;

    [ObservableProperty] private bool _isTranslated;

    [ObservableProperty] private string _translationProgress = string.Empty;

    [ObservableProperty] private bool _showTranslateButton;

    [ObservableProperty] private string _translateButtonText = string.Empty;

    private static string CollapseForPreview(string text, int maxLen)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        var one = s_whitespaceCollapse.Replace(text.Trim(), " ");
        if (one.Length <= maxLen)
            return one;
        return one[..maxLen].TrimEnd() + "…";
    }

    private static string SnippetAroundMatch(string content, string lowerFilter)
    {
        var lower = content.ToLowerInvariant();
        var idx = lower.IndexOf(lowerFilter, StringComparison.Ordinal);
        if (idx < 0)
            return CollapseForPreview(content, 200);

        const int radius = 96;
        var start = Math.Max(0, idx - radius);
        var end = Math.Min(content.Length, idx + lowerFilter.Length + radius);
        var slice = content[start..end];
        var collapsed = s_whitespaceCollapse.Replace(slice.Replace("\r", "").Replace("\n", " "), " ").Trim();
        if (start > 0)
            collapsed = "…" + collapsed;
        if (end < content.Length)
            collapsed += "…";
        return collapsed;
    }

    public void UpdateSearchHits(string? filter)
    {
        SearchHits.Clear();
        var f = filter?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(f))
            return;

        var lowerFilter = f.ToLowerInvariant();

        foreach (var cat in AllCategories)
        {
            foreach (var item in cat.Items)
            {
                var titleMatch = item.Title.ToLowerInvariant().Contains(lowerFilter);
                var fileMatch = item.File.ToLowerInvariant().Contains(lowerFilter);
                PreloadedContents.TryGetValue(item, out var body);
                var contentMatch = !string.IsNullOrEmpty(body) &&
                                   body.ToLowerInvariant().Contains(lowerFilter);

                if (!titleMatch && !fileMatch && !contentMatch)
                    continue;

                string preview;
                if (contentMatch && body != null)
                    preview = SnippetAroundMatch(body, lowerFilter);
                else if (!string.IsNullOrEmpty(body))
                    preview = CollapseForPreview(body, 220);
                else
                    preview = "Help_DocPreloadingSnippet".GetLocalized();

                SearchHits.Add(new DocSearchHit
                {
                    Item = item,
                    CategoryName = cat.CategoryName,
                    Preview = preview
                });
            }
        }
    }

    [ObservableProperty] private string _markdownContent = "Help_SelectTopicHint".GetLocalized();

    [ObservableProperty] private string _currentTitle = "Help_NoDocumentSelected".GetLocalized();

    [ObservableProperty] private string _currentCategory = string.Empty;

    [ObservableProperty] private string _currentAuthor = string.Empty;

    [ObservableProperty] private string _currentDate = string.Empty;

    [ObservableProperty] private bool _isLoading;

    [ObservableProperty] private string _markdownUriPrefix = "https://github.com/";



    private static bool NeedsTranslation()
    {
        var culture = ResourceExtensions.CurrentCulture;
        if (string.IsNullOrEmpty(culture))
            return false;
        return culture != "zh-CN" && culture != "zh-TW";
    }

    private void UpdateTranslateButtonState()
    {
        ShowTranslateButton = NeedsTranslation();
        TranslateButtonText = IsTranslated
            ? "HelpPage_ShowOriginalBtn".GetLocalized()
            : "HelpPage_TranslateBtn".GetLocalized();
    }

    public Task InitializeAsync()
    {
        var entry = new DocItem { Title = "Beta 5 本地版使用指南", File = "start.md", Category = "纳纳启动器", Author = "NanaLauncher" };
        var section = new DocCategory { CategoryName = entry.Category };
        section.Items.Add(entry);
        AllCategories.Clear();
        AllCategories.Add(section);
        PreloadedContents[entry] = """
            # 纳纳启动器 · Beta 5

            ### 第一次启动
            在游戏设置中选择本机游戏目录。建议先测试普通启动。账号、游戏路径和插件目录与旧版分开保存。

            ### 签到与实时便笺
            在账户设置中使用米游社或 HoYoLAB 登录。角色、签到和便笺直接连接对应的游戏服务，按页面提示完成登录验证。

            ### 更新与插件
            在设置中心的版本更新页选择 GitHub 直连或自定义 HTTPS 镜像。测试连接后保存，镜像地址采用前缀拼接完整 GitHub 链接。打开 GitHub Releases 下载新版并解压到新目录。插件商城读取同一仓库的公开目录，未配置时目录为空。本次测试包未包含原版的核心 DLL。

            ### 备份
            保留本地导入导出。本地版暂不支持原站的启动器账号、云存档、私有插件与开发者认证。可通过控制面板的 GitHub 反馈提交问题。旧版安装目录与数据目录请保持独立。
            """;
        return LoadDocumentAsync(entry);
    }

    public Task LoadDocumentAsync(DocItem item)
    {
        CancelTranslation();
        _currentDocument = item;
        CurrentTitle = item.Title;
        CurrentAuthor = item.Author;
        CurrentCategory = item.Category;
        IsTranslated = false;
        _translatedContent = string.Empty;
        _originalContent = PreloadedContents.TryGetValue(item, out var content) ? content : string.Empty;
        MarkdownContent = _originalContent;
        UpdateTranslateButtonState();
        return Task.CompletedTask;
    }

    private async Task TranslateDocumentAsync()
    {
        if (string.IsNullOrEmpty(_originalContent))
            return;

        var culture = ResourceExtensions.CurrentCulture;
        if (string.IsNullOrEmpty(culture))
            return;

        CancelTranslation();
        _translationCts = new CancellationTokenSource();
        var ct = _translationCts.Token;

        IsTranslating = true;
        TranslationProgress = string.Format("HelpPage_Translating".GetLocalized(), 0, "...");

        try
        {
            var result = await TranslationService.Instance.TranslateMarkdownAsync(
                _originalContent,
                culture,
                onProgress: (completed, total, currentText) =>
                {
                    App.MainWindow?.DispatcherQueue?.TryEnqueue(() =>
                    {
                        TranslationProgress = string.Format("HelpPage_Translating".GetLocalized(), completed, total);
                        MarkdownContent = currentText;
                    });
                },
                ct: ct);

            if (!ct.IsCancellationRequested)
            {
                _translatedContent = result;
                MarkdownContent = result;
                IsTranslated = true;
                TranslationProgress = "HelpPage_TranslateComplete".GetLocalized();
                UpdateTranslateButtonState();
            }
        }
        catch (OperationCanceledException)
        {
            TranslationProgress = string.Empty;
        }
        catch (Exception)
        {
            TranslationProgress = "HelpPage_TranslateFailed".GetLocalized();
        }
        finally
        {
            IsTranslating = false;
        }
    }

    [RelayCommand]
    private async Task ToggleTranslationAsync()
    {
        if (IsTranslating)
        {
            CancelTranslation();
            MarkdownContent = _originalContent;
            IsTranslated = false;
            IsTranslating = false;
            TranslationProgress = string.Empty;
            UpdateTranslateButtonState();
            return;
        }

        if (IsTranslated)
        {
            MarkdownContent = _originalContent;
            IsTranslated = false;
            UpdateTranslateButtonState();
        }
        else
        {
            if (!string.IsNullOrEmpty(_translatedContent))
            {
                MarkdownContent = _translatedContent;
                IsTranslated = true;
                UpdateTranslateButtonState();
            }
            else
            {
                await TranslateDocumentAsync();
            }
        }
    }

    private void CancelTranslation()
    {
        if (_translationCts != null)
        {
            _translationCts.Cancel();
            _translationCts.Dispose();
            _translationCts = null;
        }
    }
}