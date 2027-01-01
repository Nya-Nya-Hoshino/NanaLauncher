using NanaLauncher.Models;

namespace NanaLauncher.Services;

public sealed class ServiceStatusService
{
    // The upstream monitor has been retired. Local status views have no remote monitors.
    public Task<ServiceStatusPage> GetPageAsync(int page, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ServiceStatusPage());

    public Task<ServiceMonitorDetail> GetMonitorDetailAsync(int monitorId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ServiceMonitorDetail { MonitorId = monitorId, Name = "本地版暂不支持原站服务监控" });
}
