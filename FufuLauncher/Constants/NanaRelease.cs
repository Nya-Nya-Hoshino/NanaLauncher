using System.Diagnostics;
using System.Text.RegularExpressions;

namespace FufuLauncher.Constants;

internal static class NanaRelease
{
    public static readonly string ConfigPath = Path.Combine(AppContext.BaseDirectory, "github-repo.txt");
    public static string Repository { get; private set; } = ReadRepository();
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

    public static string Save(string input)
    {
        var repo = input.Trim();
        if (repo.Length > 0 && !ValidRepository(repo))
            return "请填写公开仓库的 owner/repo，或留空关闭更新。";
        try
        {
            File.WriteAllText(ConfigPath + ".tmp", repo);
            File.Move(ConfigPath + ".tmp", ConfigPath, true);
            Repository = repo;
            return Configured ? "已保存，检查更新和公开插件目录将使用此仓库。重启后所有入口生效。" : "已关闭更新和插件分发。";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "配置保存失败，请解压到可写目录后重试。";
        }
    }

    private static string ReadRepository()
    {
        try
        {
            var value = File.ReadAllText(ConfigPath).Trim();
            return ValidRepository(value) ? value : "";
        }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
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
