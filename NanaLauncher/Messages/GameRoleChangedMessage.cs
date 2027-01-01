/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

namespace NanaLauncher.Messages;

public sealed record GameRoleChangedMessage(string AccountId, string Uid, string Region);

public sealed record GameRolesUpdatedMessage(string AccountId);

public sealed record FeatureGameRoleChangedMessage(NanaLauncher.Services.GameRoleScope Scope);