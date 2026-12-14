using Microsoft.Extensions.Options;

namespace DecoSOP.Services.Backup;

/// <summary>
/// Runs <see cref="BinderBackupRunner"/> on its interval while the app runs. Logs outcomes only
/// (paths and messages, never page contents) and keeps the last one for the Settings page. A failed
/// run never stops the app or the schedule. Does nothing until a backup folder is set.
/// </summary>
public sealed class BinderBackupBackgroundService(
    IOptions<BinderBackupOptions> options, Func<BinderBackupRunner> createRunner, BinderBackupStatus status, TimeProvider clock,
    ILogger<BinderBackupBackgroundService> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(options.Value.Folder))
        {
            log.LogWarning("Binder backup is not set up: set BinderBackup:Folder to a folder outside the synced folders.");
            return;
        }
        var interval = TimeSpan.FromHours(Math.Max(1, options.Value.IntervalHours));
        try { await Task.Delay(TimeSpan.FromMinutes(5), clock, stoppingToken); } catch (OperationCanceledException) { return; }
        using var timer = new PeriodicTimer(interval, clock);
        do
        {
            await RunOnceAsync(stoppingToken);
        } while (await NextAsync(timer, stoppingToken));
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            var result = await createRunner().RunAsync(ct);
            status.Record(result, clock.GetUtcNow());
            if (result.Succeeded)
                log.LogInformation("Binder backup verified: {Path}; removed {Count} older backup(s).", result.BackupPath, result.Pruned.Count);
            else
                log.LogError("Binder backup failed: {Message}", result.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            // An exception leaving a background service stops the whole app: never let a backup do that.
            status.Record(new(false, null, $"The backup failed: {ex.Message}", []), clock.GetUtcNow());
            log.LogError(ex, "Binder backup failed unexpectedly");
        }
    }

    private static async Task<bool> NextAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); } catch (OperationCanceledException) { return false; }
    }
}
