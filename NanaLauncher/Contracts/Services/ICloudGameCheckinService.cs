/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using NanaLauncher.Models;

namespace NanaLauncher.Contracts.Services;

public interface ICloudGameCheckinService
{
    Task<CheckinTypeResult> ExecuteCheckinAsync(string uid, string comboToken);
}