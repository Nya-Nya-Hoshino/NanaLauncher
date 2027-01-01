/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Diagnostics;
using System.Text.Json;
using NanaLauncher.Constants;
using NanaLauncher.Contracts.Services;
using NanaLauncher.Helpers;
using NanaLauncher.Models;

namespace NanaLauncher.Services;

public class AnnouncementService : IAnnouncementService
{
    private readonly HttpClient _httpClient;
    private readonly ILocalSettingsService _localSettingsService;
    private readonly SemaphoreSlim _checkGate = new(1, 1);

    public AnnouncementService(ILocalSettingsService localSettingsService)
    {
        _localSettingsService = localSettingsService;
        _httpClient = new HttpClient(new HttpClientHandler { UseCookies = false }) { MaxResponseContentBufferSize = 65536 };
        _httpClient.Timeout = TimeSpan.FromSeconds(10);
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("NanaLauncher");
    }

    public async Task<string?> GetCurrentAnnouncementUrlAsync()
    {
        try
        {
            if (!NanaRelease.Configured) return null;
            using var reply = await _httpClient.GetAsync(NanaRelease.Route(ApiEndpoints.AnnouncementUrl));
            if (reply.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            reply.EnsureSuccessStatusCode();
            var json = await reply.Content.ReadAsStringAsync();
            var data = JsonSerializer.Deserialize<AnnouncementData>(json);

            if (data != null && NanaRelease.IsAsset(data.Info) && data.Info.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            {
                return data.Info;
            }

            return null;
        }
        catch (Exception ex)
        {
            DebugLog.Info("AnnouncementService",
                $"[AnnouncementService] Failed to get current announcement URL: {ex.Message}");
            return null;
        }
    }



    public async Task<string?> CheckForNewAnnouncementAsync()
    {
        await _checkGate.WaitAsync();
        try
        {
            var remoteUrl = await GetCurrentAnnouncementUrlAsync();

            if (string.IsNullOrEmpty(remoteUrl))
            {
                return null;
            }

            string localUrl = string.Empty;
            var cachedUrlObj =
                await _localSettingsService.ReadSettingAsync(LocalSettingsService.LastAnnouncementUrlKey);
            if (cachedUrlObj is string cachedUrl)
            {
                localUrl = cachedUrl;
            }

            if (string.Equals(remoteUrl, localUrl, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (await ShouldSuppressDuringGameAsync())
            {
                return null;
            }

            await _localSettingsService.SaveSettingAsync(LocalSettingsService.LastAnnouncementUrlKey, remoteUrl);
            return remoteUrl;
        }
        catch (Exception ex)
        {
            DebugLog.Info("AnnouncementService",
                $"[AnnouncementService] Error in announcement update check: {ex.Message}");
            return null;
        }
        finally
        {
            _checkGate.Release();
        }
    }

    private async Task<bool> ShouldSuppressDuringGameAsync()
    {
        try
        {
            var settingObj =
                await _localSettingsService.ReadSettingAsync(LocalSettingsService.SuppressAnnouncementInGameKey);
            bool isEnabled = settingObj == null || Convert.ToBoolean(settingObj);

            if (!isEnabled)
            {
                return false;
            }

            return await GameProcessHelper.IsGameRunningAsync();
        }
        catch (Exception ex)
        {
            DebugLog.Info("AnnouncementService",
                $"[AnnouncementService] Error checking game running state: {ex.Message}");
            return false;
        }
    }
}