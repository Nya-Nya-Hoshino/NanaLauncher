/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

namespace NanaLauncher.Contracts.Services
{
    public interface IUidLookupService
    {
        Task<IReadOnlyList<string>> LoadAndWriteUidsAsync();
    }
}