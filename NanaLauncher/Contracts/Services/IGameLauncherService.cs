/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using NanaLauncher.Services;

namespace NanaLauncher.Contracts.Services
{
    public interface IGameLauncherService
    {
        bool IsGamePathSelected();
        string GetGamePath();
        Task SaveGamePathAsync(string path);
        Task<bool> GetUseInjectionAsync();
        Task SetUseInjectionAsync(bool useInjection);

        Task<string> GetCustomLaunchParametersAsync();
        Task SetCustomLaunchParametersAsync(string parameters);
        Task<bool> GetIsCustomLaunchParametersEnabledAsync();
        Task SetIsCustomLaunchParametersEnabledAsync(bool enabled);

        Task<bool> GetUsingHoyolabAccountAsync();
        Task SetUsingHoyolabAccountAsync(bool value);

        Task<LaunchResult> LaunchGameAsync(CancellationToken cancellationToken = default);
        Task StopBetterGIAsync();
    }
}