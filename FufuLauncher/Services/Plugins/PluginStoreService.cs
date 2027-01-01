/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FufuLauncher.Constants;
using FufuLauncher.Models;
using FufuLauncher.Helpers;
using FufuLauncher.Services.PluginMirror;

namespace FufuLauncher.Services;

public class PluginStoreService
{
    private readonly HttpClient _httpClient;

    private static readonly string ClientVersion =
        Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "1.0.0.0";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public PluginStoreService() : this(new HttpClientHandler { UseCookies = false }) { }

    internal PluginStoreService(HttpMessageHandler handler)
    {

        _httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(30),
            DefaultRequestHeaders =
            {
                UserAgent =
                {
                    new System.Net.Http.Headers.ProductInfoHeaderValue("NanaLauncher", ClientVersion)
                },
                Accept = { new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json") }
            }
        };
    }

    private static void CheckBodyForErrorGate(string body, string pluginId)
    {
        if (string.IsNullOrWhiteSpace(body) || !body.TrimStart().StartsWith("{"))
            return;

        try
        {
            var gateResponse = JsonSerializer.Deserialize<GateErrorResponse>(body, JsonOptions);
            if (gateResponse == null || gateResponse.Retcode == 0)
                return;

            if (gateResponse.Retcode == 403)
            {
                if (gateResponse.Data?.VerifyUrl != null)
                {
                    DebugLog.Info("PluginStoreService",
                        $"[PluginStoreService] Captcha gate detected for plugin {pluginId}: {gateResponse.Data.VerifyUrl}");
                    throw new CaptchaRequiredException(gateResponse.Data.VerifyUrl, pluginId);
                }

                throw new InvalidOperationException(gateResponse.Message ?? "PluginStoreAccessDenied".GetLocalized());
            }

            if (gateResponse.Retcode == 404)
            {
                throw new PrivatePluginAccessException(pluginId,
                    gateResponse.Message ?? "PluginStorePrivateAccessRequired".GetLocalized());
            }

            throw new InvalidOperationException(
                gateResponse.Message ?? $"Server error (retcode={gateResponse.Retcode})");
        }
        catch (JsonException)
        {
        }
        catch (CaptchaRequiredException)
        {
            throw;
        }
        catch (PrivatePluginAccessException)
        {
            throw;
        }
        catch (InvalidOperationException)
        {
            throw;
        }
    }

    private async Task<List<PluginStoreItem>> ReadCatalogAsync()
    {
        if (!NanaRelease.Configured) return new();
        using var request = new HttpRequestMessage(HttpMethod.Get, NanaRelease.Assets + "plugins.json");
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return new();
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(2 * 1024 * 1024);
        var json = await response.Content.ReadAsStringAsync();
        using var manifest = JsonDocument.Parse(json);
        if (manifest.RootElement.ValueKind != JsonValueKind.Object ||
            !manifest.RootElement.TryGetProperty("plugins", out var plugins) || plugins.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("发布目录缺少 plugins 数组。");
        var data = JsonSerializer.Deserialize<PluginListData>(json, JsonOptions)
            ?? throw new InvalidDataException("GitHub 插件目录格式错误。");
        if (data.Plugins == null) throw new InvalidDataException("插件列表为空。");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in data.Plugins)
        {
            if (item == null || item.IsPrivate || string.IsNullOrWhiteSpace(item.Id) ||
                !System.Text.RegularExpressions.Regex.IsMatch(item.Id, @"\A[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,99}\z") ||
                string.IsNullOrWhiteSpace(item.Name) || !ids.Add(item.Id))
                throw new InvalidDataException("插件目录包含私有、空白或重复 ID。");
            if (string.IsNullOrWhiteSpace(item.DownloadUrl) && string.IsNullOrWhiteSpace(item.LuaInstallUrl))
                throw new InvalidDataException("插件缺少下载地址。");
            if (item.DownloadUrl == null || item.LuaInstallUrl == null || item.LuaUninstallUrl == null || item.Category == null)
                throw new InvalidDataException("可选 URL 请留空字符串或省略。");
            if (item.GameVersionRule == null)
                throw new InvalidDataException("game_versions 请留空字符串或省略。");
            if (!string.IsNullOrWhiteSpace(item.GameVersionRule) &&
                PluginGameVersionGuard.Evaluate(item.GameVersionRule, "0.0").Support ==
                PluginGameVersionSupport.Malformed)
                throw new InvalidDataException("game_versions 规则格式错误。");
            if (!string.IsNullOrWhiteSpace(item.DownloadUrl)) NanaRelease.RequirePlugin(item.DownloadUrl, item.FileHash);
            if (!string.IsNullOrWhiteSpace(item.LuaInstallUrl)) NanaRelease.RequirePlugin(item.LuaInstallUrl, item.LuaHash);
            if (!string.IsNullOrEmpty(item.IconUrl) && !NanaRelease.IsAsset(item.IconUrl))
                throw new InvalidDataException("插件图标需要来自当前 GitHub 发布仓库。");
            if (item.Screenshots == null || item.Screenshots.Any(img => !NanaRelease.IsAsset(img)))
                throw new InvalidDataException("插件截图地址无效。");
            if (!string.IsNullOrWhiteSpace(item.LuaUninstallUrl))
                throw new InvalidDataException("Beta 4 暂不支持云端卸载脚本。");
        }
        return data.Plugins;
    }

    public async Task<PluginListData> GetPluginListAsync(
        string? category = null,
        string? search = null,
        string sort = "popular",
        int page = 1,
        int pageSize = 20)
    {
        IEnumerable<PluginStoreItem> items = await ReadCatalogAsync();
        if (!string.IsNullOrWhiteSpace(category) && category != "all")
            items = items.Where(p => string.Equals(p.Category, category, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(search))
            items = items.Where(p => (p.Name + " " + p.Description + " " + p.Developer)
                .Contains(search, StringComparison.OrdinalIgnoreCase));
        var ordered = (sort == "popular" ? items.OrderByDescending(p => p.Downloads)
            : items.OrderByDescending(p => p.UpdatedAt)).ToList();
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        return new PluginListData { Total = ordered.Count, Page = page,
            Plugins = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList() };
    }

    public async Task<PluginStoreItem?> GetPluginDetailAsync(string pluginId, string? accessToken = null) =>
        (await ReadCatalogAsync()).FirstOrDefault(p => p.Id.Equals(pluginId, StringComparison.OrdinalIgnoreCase));

    public async Task<List<PluginStoreCategory>> GetCategoriesAsync() =>
        (await ReadCatalogAsync()).Select(p => p.Category).Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct().Select(c => new PluginStoreCategory { Key = c, DisplayName = c }).ToList();

    public async Task<PluginStatsData> GetPluginStatsAsync(string pluginId, string? accessToken = null)
    {
        var item = await GetPluginDetailAsync(pluginId);
        return new PluginStatsData { Id = pluginId, Name = item?.Name ?? "", Total = item?.Downloads ?? 0 };
    }

    public async Task<LeaderboardData> GetLeaderboardAsync(int limit = 20) =>
        new LeaderboardData { Leaderboard = (await ReadCatalogAsync())
            .OrderByDescending(p => p.Downloads).Take(limit)
            .Select(p => new LeaderboardEntry { Id = p.Id, Name = p.Name, Total = p.Downloads }).ToList() };

    public Task<DownloadTokenResponse> GetDownloadTokenAsync(string pluginId,
        string geetestCaptchaId, string lotNumber, string passToken,
        string genTime, string captchaOutput) =>
        Task.FromException<DownloadTokenResponse>(new NotSupportedException("GitHub 公开插件无需下载令牌。"));

    public Task<PrivateAccessResponse> GetPrivateAccessAsync(string pluginId, string accessKey) =>
        Task.FromException<PrivateAccessResponse>(new NotSupportedException("本地版暂不支持私有插件，请选择 GitHub 公开插件。"));

    public async Task<string> DownloadLuaScriptAsync(string luaUrl, string? expectedHash = null,
        string? dlToken = null, string? accessToken = null)
    {
        NanaRelease.RequirePlugin(luaUrl, expectedHash);
        var url = NanaRelease.Route(luaUrl);

        try
        {
            DebugLog.Info("PluginStoreService", $"[PluginStoreService] Downloading Lua script: {url}");
            using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseContentRead);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStringAsync();

            CheckBodyForErrorGate(body, ExtractPluginIdFromUrl(luaUrl));

            if (!string.IsNullOrWhiteSpace(expectedHash))
            {
                DebugLog.Info("PluginStoreService", $"[PluginStoreService] Verifying Lua script hash...");
                PluginVerifier.VerifyLuaHash(body, expectedHash);
            }

            return body;
        }
        catch (CaptchaRequiredException)
        {
            throw;
        }
        catch (PrivatePluginAccessException)
        {
            throw;
        }
        catch (HashMismatchException)
        {
            throw;
        }
        catch (HttpRequestException ex) when (ex.InnerException is System.Net.Sockets.SocketException)
        {
            throw new InvalidOperationException("PluginStoreDownloadLuaFailed".GetLocalized(), ex);
        }
        catch (Exception ex)
        {
            DebugLog.Info("PluginStoreService", $"[PluginStoreService] Error downloading Lua script: {ex.Message}");
            throw new InvalidOperationException(string.Format("PluginStoreDownloadLuaError".GetLocalized(), ex.Message),
                ex);
        }
    }

    public async Task DownloadFileAsync(string fileUrl, string destinationPath,
        IProgress<DownloadProgressInfo>? progress = null, string? expectedHash = null,
        string? dlToken = null, string? accessToken = null,
        CancellationToken cancellationToken = default)
    {
        NanaRelease.RequirePlugin(fileUrl, expectedHash);
        await DownloadFileCoreAsync(fileUrl, destinationPath, progress, expectedHash,
            checkErrorGate: true, cancellationToken);
    }

    internal async Task DownloadFileCoreAsync(string url, string destinationPath,
        IProgress<DownloadProgressInfo>? progress, string? expectedHash,
        bool checkErrorGate, CancellationToken cancellationToken)
    {
        try
        {
            DebugLog.Info("PluginStoreService", $"[PluginStoreService] Downloading file: {url} -> {destinationPath}");

            NanaRelease.RequirePlugin(url, expectedHash);
            using var response =
                await _httpClient.GetAsync(NanaRelease.Route(url), HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            response.EnsureSuccessStatusCode();
            var contentType = response.Content.Headers.ContentType?.MediaType ?? "";
            if (contentType.Contains("json"))
            {
                var body = await response.Content.ReadAsStringAsync();
                if (checkErrorGate)
                {
                    CheckBodyForErrorGate(body, ExtractPluginIdFromUrl(url));
                }

                throw new InvalidOperationException(
                    string.Format("PluginStoreHttpError".GetLocalized(), (int)response.StatusCode,
                        body.Length > 200 ? body[..200] : body));
            }

            var totalBytes = response.Content.Headers.ContentLength ?? -1;

            await using var contentStream = await response.Content.ReadAsStreamAsync();
            await using var fileStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write,
                FileShare.None, 8192, useAsync: true);

            using var sha256 = System.Security.Cryptography.SHA256.Create();
            var buffer = new byte[8192];
            var totalRead = 0L;
            int bytesRead;

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var lastReportBytes = 0L;
            var lastReportMs = 0L;
            const long reportIntervalMs = 200;

            while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) > 0)
            {
                await fileStream.WriteAsync(buffer, 0, bytesRead, cancellationToken);

                if (!string.IsNullOrWhiteSpace(expectedHash))
                {
                    sha256.TransformBlock(buffer, 0, bytesRead, null, 0);
                }

                totalRead += bytesRead;

                var elapsedMs = stopwatch.ElapsedMilliseconds;
                if (progress != null && (elapsedMs - lastReportMs >= reportIntervalMs || totalRead == totalBytes))
                {
                    var deltaBytes = totalRead - lastReportBytes;
                    var deltaMs = elapsedMs - lastReportMs;
                    var speed = deltaMs > 0 ? (long)(deltaBytes * 1000.0 / deltaMs) : 0;

                    var percent = totalBytes > 0 ? (double)totalRead / totalBytes * 100.0 : 0.0;

                    progress.Report(new DownloadProgressInfo
                    {
                        Percent = Math.Round(percent, 1),
                        BytesDownloaded = totalRead,
                        TotalBytes = totalBytes,
                        SpeedBytesPerSecond = speed,
                        StatusText = string.Format("PluginStoreDownloading".GetLocalized(), (int)percent)
                    });

                    lastReportBytes = totalRead;
                    lastReportMs = elapsedMs;
                }
            }

            await fileStream.FlushAsync();

            if (!string.IsNullOrWhiteSpace(expectedHash))
            {
                sha256.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                var actualHash = PluginVerifier.BytesToHex(sha256.Hash!);

                DebugLog.Info("PluginStoreService", $"[PluginStoreService] Verifying downloaded file hash...");
                if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    DebugLog.Info("PluginStoreService",
                        $"[PluginStoreService] HASH MISMATCH: expected={expectedHash[..16]}... actual={actualHash[..16]}...");

                    await fileStream.DisposeAsync();

                    try
                    {
                        File.Delete(destinationPath);
                    }
                    catch (Exception ex)
                    {
                        DebugLog.Info("PluginStoreService",
                            $"[PluginStoreService] Failed to delete bad file: {ex.Message}");
                    }

                    throw new HashMismatchException("PluginStoreHashMismatch".GetLocalized());
                }

                DebugLog.Info("PluginStoreService", $"[PluginStoreService] Hash verified OK");
            }
        }
        catch (CaptchaRequiredException)
        {
            throw;
        }
        catch (PrivatePluginAccessException)
        {
            throw;
        }
        catch (HashMismatchException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            DebugLog.Info("PluginStoreService",
                $"[PluginStoreService] Download cancelled, cleaning up partial file: {destinationPath}");
            try
            {
                File.Delete(destinationPath);
            }
            catch (Exception ex)
            {
                DebugLog.Info("PluginStoreService",
                    $"[PluginStoreService] Failed to delete partial file: {ex.Message}");
            }

            throw;
        }
        catch (HttpRequestException ex) when (ex.InnerException is System.Net.Sockets.SocketException)
        {
            DebugLog.Info("PluginStoreService",
                $"[PluginStoreService] Server unreachable during file download: {ex.Message}");
            throw new InvalidOperationException("PluginStoreDownloadFileFailed".GetLocalized(), ex);
        }
        catch (Exception ex)
        {
            DebugLog.Info("PluginStoreService", $"[PluginStoreService] Error downloading file: {ex.Message}");
            throw new InvalidOperationException(
                string.Format("PluginStoreDownloadFileError".GetLocalized(), ex.Message), ex);
        }
    }

    private static string ExtractPluginIdFromUrl(string url)
    {
        try
        {
            var uri = new Uri(url);
            var segments = uri.AbsolutePath.Trim('/').Split('/');
            if (segments.Length >= 3)
            {
                var fileName = segments[^1];
                var dotIndex = fileName.LastIndexOf('.');
                return dotIndex > 0 ? fileName[..dotIndex] : fileName;
            }
        }
        catch
        {
        }

        return "unknown";
    }


}

public class CaptchaRequiredException : Exception
{
    public string VerifyUrl
    {
        get;
    }

    public string PluginId
    {
        get;
    }

    public CaptchaRequiredException(string verifyUrl, string pluginId)
        : base($"Captcha required for plugin '{pluginId}'")
    {
        VerifyUrl = verifyUrl;
        PluginId = pluginId;
    }
}

public class PrivatePluginAccessException : Exception
{
    public string PluginId
    {
        get;
    }

    public PrivatePluginAccessException(string pluginId, string message)
        : base(message)
    {
        PluginId = pluginId;
    }
}

public class PluginListData
{
    [JsonPropertyName("total")]
    public int Total
    {
        get;
        set;
    }

    [JsonPropertyName("page")]
    public int Page
    {
        get;
        set;
    }

    [JsonPropertyName("plugins")]
    public List<PluginStoreItem> Plugins
    {
        get;
        set;
    } = new();
}

public class PluginListResponse : PluginListData
{
}

public class CategoriesData
{
    [JsonPropertyName("categories")]
    public List<PluginStoreCategory> Categories
    {
        get;
        set;
    } = new();
}

public class PluginStatsData
{
    [JsonPropertyName("id")]
    public string Id
    {
        get;
        set;
    } = string.Empty;

    [JsonPropertyName("name")]
    public string Name
    {
        get;
        set;
    } = string.Empty;

    [JsonPropertyName("total")]
    public long Total
    {
        get;
        set;
    }

    [JsonPropertyName("daily")]
    public List<DailyStat> Daily
    {
        get;
        set;
    } = new();

    [JsonPropertyName("monthly")]
    public List<MonthlyStat> Monthly
    {
        get;
        set;
    } = new();
}

public class DailyStat
{
    [JsonPropertyName("date")]
    public string Date
    {
        get;
        set;
    } = string.Empty;

    [JsonPropertyName("count")]
    public long Count
    {
        get;
        set;
    }
}

public class MonthlyStat
{
    [JsonPropertyName("month")]
    public string Month
    {
        get;
        set;
    } = string.Empty;

    [JsonPropertyName("count")]
    public long Count
    {
        get;
        set;
    }
}

public class LeaderboardData
{
    [JsonPropertyName("leaderboard")]
    public List<LeaderboardEntry> Leaderboard
    {
        get;
        set;
    } = new();
}

public class LeaderboardEntry
{
    [JsonPropertyName("id")]
    public string Id
    {
        get;
        set;
    } = string.Empty;

    [JsonPropertyName("name")]
    public string Name
    {
        get;
        set;
    } = string.Empty;

    [JsonPropertyName("total")]
    public long Total
    {
        get;
        set;
    }
}

public class DownloadTokenResponse
{
    [JsonPropertyName("dl_token")]
    public string DlToken
    {
        get;
        set;
    } = string.Empty;

    [JsonPropertyName("plugin_id")]
    public string PluginId
    {
        get;
        set;
    } = string.Empty;

    [JsonPropertyName("expires_in")]
    public int ExpiresIn
    {
        get;
        set;
    }
}

public class PrivateAccessResponse
{
    [JsonPropertyName("archive_password")]
    public string? ArchivePassword
    {
        get;
        set;
    }

    [JsonPropertyName("plugin")]
    public PluginStoreItem? Plugin
    {
        get;
        set;
    }

    [JsonPropertyName("access_token")]
    public string AccessToken
    {
        get;
        set;
    } = string.Empty;

    [JsonPropertyName("expires_in")]
    public int ExpiresIn
    {
        get;
        set;
    }
}

public class GateErrorResponse
{
    [JsonPropertyName("retcode")]
    public int Retcode
    {
        get;
        set;
    }

    [JsonPropertyName("message")]
    public string Message
    {
        get;
        set;
    } = string.Empty;

    [JsonPropertyName("data")]
    public GateErrorData? Data
    {
        get;
        set;
    }
}

public class GateErrorData
{
    [JsonPropertyName("verify_url")]
    public string? VerifyUrl
    {
        get;
        set;
    }
}