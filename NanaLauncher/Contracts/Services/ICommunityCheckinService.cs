/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using NanaLauncher.Models;

namespace NanaLauncher.Contracts.Services;

public interface ICommunityCheckinService
{
    Task<CheckinTypeResult> ExecuteCheckinAsync(AccountCredentials account);
}
