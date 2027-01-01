using System.Diagnostics;
using System.Text.RegularExpressions;

namespace FufuLauncher.Constants;

internal static class NanaRelease
{
    public static readonly string ConfigPath = Path.Combine(AppContext.BaseDirectory, "github-repo.txt");
    public static string Repository { get; private set; } = "";
    public static string Mirror { get; private set; } = "";

    static NanaRelease()
    {
        try
        {
            var lines = File.ReadAllLines(ConfigPath);
            if (lines.Length > 0 && ValidRepository(lines[0].Trim())) Repository = lines[0].Trim();
            if (lines.Length > 1 && ValidMirror(lines[1].Trim())) Mirror = lines[1].Trim().TrimEnd('/');
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static bool ValidMirror(string value) =>
        Regex.IsMatch(value, @"\Ahttps://[a-zA-Z0-9.-]+(?::[0-9]{1,5})?(?:/[A-Za-z0-9_-]+)*/?\z") &&
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.HostNameType == UriHostNameType.Dns &&
        uri.Host.Contains('.') && !uri.IsLoopback && uri.Port > 0;

    // Only wrap canonical public release files after repository and path validation.
    public static string Route(string url) => Mirror.Length > 0 && IsAsset(url) ? Mirror + "/" + url : url;

    public static string PackageUrl(string repo, string prefix, string version)
    {
        if (!ValidRepository(repo) || !Version.TryParse(version, out var parsed) || parsed.Revision < 0 || parsed.ToString(4) != version ||
            (prefix.Length > 0 && !ValidMirror(prefix))) return "";
        var asset = $"https://github.com/{repo}/releases/download/v{version}/NanaLauncher-{version}-win-x64.zip";
        return prefix.Length == 0 ? asset : prefix.TrimEnd('/') + "/" + asset;
    }

    public static async Task<string> ProbeAsync(string input, string prefix, Action<string>? onVersion = null)
    {
        var repo = input.Trim();
        if (!ValidRepository(repo)) return "请填写公开仓库名 owner/repo。";
        var mirror = prefix.Trim();
        if (mirror.Length > 0 && !ValidMirror(mirror)) return "请填写 HTTPS 镜像前缀，地址中请勿包含密钥或参数。";
        var url = $"https://github.com/{repo}/releases/latest/download/Update.json";
        if (mirror.Length > 0) url = mirror.TrimEnd('/') + "/" + url;
        try
        {
            using var client = new HttpClient(new HttpClientHandler { UseCookies = false })
                { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 65536 };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NanaLauncher");
            var watch = Stopwatch.StartNew();
            using var response = await client.GetAsync(url);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return "该线路未找到公开版本清单，请检查仓库和最新 Release。";
            if (!response.IsSuccessStatusCode) return $"连接失败，HTTP {(int)response.StatusCode}。";
            using var doc = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("Version", out var version) &&
                version.ValueKind == System.Text.Json.JsonValueKind.String && Version.TryParse(version.GetString(), out _))
            {
                onVersion?.Invoke(version.GetString()!);
                return $"连接成功 · v{version.GetString()} · {watch.ElapsedMilliseconds} ms";
            }
            return "返回内容缺少有效版本号，请核对镜像前缀。";
        }
        catch (OperationCanceledException) { return "线路测试超时，请检查网络或切换线路。"; }
        catch (HttpRequestException) { return "连接失败，请检查网络、仓库和镜像地址。"; }
        catch (System.Text.Json.JsonException) { return "返回内容不是有效的版本清单，请核对镜像前缀。"; }
    }

    public static bool Configured => Repository.Length != 0;
    public static string Home => Configured ? "https://github.com/" + Repository : "https://github.com";
    public static string Releases => Home + "/releases";
    public static string Assets => Configured ? Releases + "/latest/download/" : "nana-disabled://unconfigured/";
    public const string Disabled = "nana-disabled://retired";

    public static bool ValidRepository(string value)
    {
        return Regex.IsMatch(value, @"\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_][A-Za-z0-9_.-]{0,99}\z")
                && !value.EndsWith(".git", StringComparison.OrdinalIgnoreCase);
    }

    public static string Save(string input, string prefix)
    {
        var mirror = prefix.Trim();
        if (mirror.Length > 0 && !ValidMirror(mirror)) return "请填写 HTTPS 镜像前缀，地址中请勿包含密钥或参数。";
        var repo = input.Trim();
        if (repo.Length > 0 && !ValidRepository(repo))
            return "请填写公开仓库的 owner/repo，或留空关闭更新。";
        try
        {
            File.WriteAllLines(ConfigPath + ".tmp", new[] { repo, mirror.TrimEnd('/') });
            File.Move(ConfigPath + ".tmp", ConfigPath, true);
            Repository = repo;
            Mirror = mirror.TrimEnd('/');
            return Configured ? "已保存 GitHub 仓库和连接方式。" : "已关闭更新和插件分发。";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "配置保存失败，请解压到可写目录后重试。";
        }
    }

    public static bool IsAsset(string? url)
    {
        if (!Configured || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.Host != "github.com" || !uri.IsDefaultPort ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0) return false;
        var prefix = "/" + Repository + "/releases/";
        return url.StartsWith("https://github.com" + prefix, StringComparison.OrdinalIgnoreCase) &&
            uri.AbsolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            Regex.IsMatch(uri.AbsolutePath.Substring(prefix.Length),
                @"\A(latest/download|download/[a-zA-Z0-9_.-]+)/[a-zA-Z0-9_][a-zA-Z0-9_.-]*\z");
    }

    public static void RequirePlugin(string url, string? hash)
    {
        if (!IsAsset(url) || hash == null || !Regex.IsMatch(hash, @"\A[0-9a-fA-F]{64}\z"))
            throw new InvalidDataException("插件需要来自已配置的 GitHub Releases，并提供 SHA-256 校验值。");
    }

    public static bool Open(bool allVersions)
    {
        try
        {
            if (!Configured)
            {
                if (!File.Exists(ConfigPath)) File.WriteAllText(ConfigPath, "");
                return Process.Start(new ProcessStartInfo("notepad.exe", $"\"{ConfigPath}\"")
                    { UseShellExecute = false }) != null;
            }
            return Process.Start(new ProcessStartInfo(Releases + (allVersions ? "" : "/latest"))
                { UseShellExecute = true }) != null;
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            return false;
        }
    }
}
