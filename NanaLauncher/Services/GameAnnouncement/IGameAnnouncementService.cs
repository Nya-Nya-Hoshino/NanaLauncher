/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using NanaLauncher.Models.GameAnnouncement;

namespace NanaLauncher.Services.GameAnnouncement
{
    public interface IGameAnnouncementService
    {
        Task<AnnouncementWrapper?> GetAnnouncementsAsync(
            string languageCode,
            AnnouncementRegion region,
            bool forceRefresh,
            CancellationToken token = default);
    }
}