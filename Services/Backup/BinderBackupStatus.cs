namespace DecoSOP.Services.Backup;

/// <summary>When a backup run ended, and what it did.</summary>
public sealed record BinderBackupRun(DateTimeOffset At, BinderBackupResult Result);

/// <summary>
/// The automatic Binder backup's last run and last verified backup, for the Settings page. Kept in
/// memory: after a restart the first run (a few minutes in) fills it again.
/// </summary>
public sealed class BinderBackupStatus
{
    private volatile BinderBackupRun? _last;
    private volatile BinderBackupRun? _lastVerified;

    public BinderBackupRun? Last => _last;

    /// <summary>The last run that made a verified backup. A later failed run leaves it as it is.</summary>
    public BinderBackupRun? LastVerified => _lastVerified;

    public void Record(BinderBackupResult result, DateTimeOffset at)
    {
        var run = new BinderBackupRun(at, result);
        if (result.Succeeded) _lastVerified = run;
        _last = run;
    }
}
