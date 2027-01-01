/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Security.Cryptography;
using CommunityToolkit.Mvvm.Messaging;
using FufuLauncher.Helpers;
using FufuLauncher.Messages;

namespace FufuLauncher.Services;

public class HashValidationService
{
    public static string CapturePath => Path.Combine(AppContext.BaseDirectory, "CaptureApp.exe");

    public static async Task<string?> CaptureErrorAsync(string directory)
    {
        var exe = Path.Combine(directory, "CaptureApp.exe");
        var manifest = Path.Combine(directory, "Assets", "Launcher", "hash.txt");
        var hashes = File.Exists(manifest) ? await File.ReadAllLinesAsync(manifest) : Array.Empty<string>();
        // The community build ships an empty placeholder without the optional helper.
        if (!File.Exists(exe) && hashes.All(string.IsNullOrWhiteSpace)) return null;
        if (hashes.Length < 2 || hashes[1].Trim().Length != 128 || !hashes[1].Trim().All(Uri.IsHexDigit))
            return "祈愿记录组件的 SHA-512 清单缺失或格式错误，已阻止运行。";
        if (!File.Exists(exe)) return "祈愿记录组件 CaptureApp.exe 缺失，请检查安装包。";
        return await VerifyFileHashAsync(exe, hashes[1].Trim()) ? null
            : "祈愿记录组件 CaptureApp.exe 校验不通过，已阻止运行。";
    }

    public static async Task ValidateFilesAsync()
    {
        try
        {
            var error = await CaptureErrorAsync(AppContext.BaseDirectory);
            if (error != null) SendNotification("HashCheck_Failed".GetLocalized(), error, NotificationType.Error);
        }
        catch (Exception ex)
        {
            SendNotification("HashCheck_Exception".GetLocalized(),
                string.Format("HashCheck_ExceptionMsg".GetLocalized(), ex.Message), NotificationType.Error);
        }
    }

    private static async Task<bool> VerifyFileHashAsync(string filePath, string expectedHash)
    {
        if (!File.Exists(filePath)) return false;

        using var sha512 = SHA512.Create();
        using var stream = File.OpenRead(filePath);

        byte[] hashBytes = await sha512.ComputeHashAsync(stream);
        string actualHash = BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();

        return actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase);
    }

    private static void SendNotification(string title, string message, NotificationType type)
    {
        WeakReferenceMessenger.Default.Send(new NotificationMessage(title, message, type, 8000));
    }
}