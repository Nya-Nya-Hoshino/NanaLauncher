/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using FufuLauncher.Contracts.Services;

namespace FufuLauncher.Services;

public sealed record PluginAuditEntry(
    string FolderName,
    string FileName,
    string FullPath,
    string? ConfigFilePath,
    bool IsEnabled);

public sealed class PluginAuditReporter
{
    public const string ReportStateKey = "PluginAuditReportState";

    public PluginAuditReporter(ILocalSettingsService settings, PluginProvenanceStore provenance) { }

    // Keep the existing interface for local plugin inventory callers.
    public Task ScanAsync(IReadOnlyList<PluginAuditEntry> plugins, CancellationToken cancellationToken = default) => Task.CompletedTask;
}
