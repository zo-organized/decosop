using Microsoft.Extensions.Options;

namespace DecoSOP.Services.Backup;

/// <summary>
/// Runs <see cref="BinderBackupRunner"/> on its interval while the app runs. Logs outcomes only
/// (paths and messages, never page contents). Does nothing until a backup folder is set.
/// </summary>
public sealed class BinderBackupBackgroundService(
    IOptions<BinderBackupOptions> options, Func<BinderBackupRunner> createRunner, ILogger<BinderBackupBackgroundService> log)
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
        try { await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken); } catch (OperationCanceledException) { return; }
        using var timer = new PeriodicTimer(interval);
        do
        {
            var result = await createRunner().RunAsync(stoppingToken);
            if (result.Succeeded)
                log.LogInformation("Binder backup verified: {Path}; removed {Count} older backup(s).", result.BackupPath, result.Pruned.Count);
            else
                log.LogError("Binder backup failed: {Message}", result.Message);
        } while (await NextAsync(timer, stoppingToken));
    }

    private static async Task<bool> NextAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); } catch (OperationCanceledException) { return false; }
    }
}
