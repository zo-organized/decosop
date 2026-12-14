using DecoSOP.Services.Backup;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// The scheduled Binder backup when its share is unavailable (Appendix A 4.18): a real host, the real
/// runner and a real SQLite Binder, with only the clock sped up. The share is a folder that is
/// taken away (a file stands at its place, so it cannot be opened or made again) and comes back, so no
/// network or admin rights are needed.
/// </summary>
[Collection("binder backup")]   // one backup runs at a time in a process, so the backup tests take turns
public sealed class BinderBackupScheduleTests : IDisposable
{
    private readonly SopBinder _b = new();
    private readonly ErrorLog _log = new();

    public void Dispose() => _b.Dispose();

    private string Share => Path.Combine(_b.Dir, "share");
    private string Away => Path.Combine(_b.Dir, "share-away");
    private string Folder => Path.Combine(Share, "Binder");

    [Fact]
    public async Task WhileTheShareIsUnavailable_TheAppKeepsRunning_TheFailureShows_AndALaterRunSucceeds()
    {
        Directory.CreateDirectory(Share);
        Action? betweenRuns = null;
        var options = new BinderBackupOptions { Folder = Folder, Keep = 1 };
        using var host = Build(options, () =>
        {
            Interlocked.Exchange(ref betweenRuns, null)?.Invoke();   // as the next run starts, so never under one
            return new BinderBackupRunner(_b.OnlinePath, options, [_b.Root], new StepClock());
        });
        var status = host.Services.GetRequiredService<BinderBackupStatus>();
        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        await host.StartAsync();

        await UntilAsync(() => status.LastVerified is not null);

        betweenRuns = () => { Directory.Move(Share, Away); File.WriteAllText(Share, "the share is not there"); };
        await UntilAsync(() => status.Last is { Result.Succeeded: false });
        var good = status.LastVerified!;   // still shown beside the failure
        await UntilAsync(() => _log.Errors.Any(m => m.StartsWith("Binder backup failed")));
        Assert.False(stopping.IsCancellationRequested);
        Assert.NotEqual("", status.Last!.Result.Message);
        var kept = Path.Combine(Away, "Binder", Path.GetFileName(good.Result.BackupPath!));
        Assert.True(File.Exists(kept));
        Assert.Null(await BinderBackupRunner.VerifyAsync(kept, default));

        betweenRuns = () => { File.Delete(Share); Directory.Move(Away, Share); };
        await UntilAsync(() => status.Last!.Result.Succeeded && status.LastVerified!.Result.BackupPath != good.Result.BackupPath);
        Assert.False(stopping.IsCancellationRequested);
        await host.StopAsync();
    }

    [Fact]
    public async Task AnUnexpectedError_NeverStopsTheAppOrTheSchedule()
    {
        var options = new BinderBackupOptions { Folder = Path.Combine(_b.Dir, "backups") };
        var runs = 0;
        using var host = Build(options, () => Interlocked.Increment(ref runs) == 1
            ? throw new ArgumentException("boom") : new BinderBackupRunner(_b.OnlinePath, options, [], new StepClock()));
        var status = host.Services.GetRequiredService<BinderBackupStatus>();
        await host.StartAsync();

        await UntilAsync(() => status.LastVerified is not null);

        Assert.Contains("Binder backup failed unexpectedly", _log.Errors);
        Assert.False(host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested);
        await host.StopAsync();
    }

    [Theory]
    [InlineData(@"\\localhost\decosop-no-such-share\Binder")]   // a network path, with no such share
    [InlineData("C:\\bad\0name")]                               // not a usable path at all
    public async Task ANetworkOrUnusableFolder_GivesAFailedResult_NotAnException(string folder)
    {
        if (!OperatingSystem.IsWindows()) return;
        var result = await new BinderBackupRunner(_b.OnlinePath, new BinderBackupOptions { Folder = folder }, [_b.Root], TimeProvider.System).RunAsync();
        Assert.False(result.Succeeded);
        Assert.NotEqual("", result.Message);
    }

    [Fact]
    public async Task AnyErrorInsideARun_GivesAFailedResult()
    {
        var options = new BinderBackupOptions { Folder = Path.Combine(_b.Dir, "backups") };
        var result = await new BinderBackupRunner(_b.OnlinePath, options, [], TimeProvider.System,
            (_, _) => throw new ArgumentException("not one of the expected kinds")).RunAsync();
        Assert.False(result.Succeeded);
        Assert.Empty(Directory.GetFiles(options.Folder));   // its staging file is gone
    }

    /// <summary>The free-space check that used to throw on a network path, whether or not the share is there.</summary>
    [Fact]
    public void FreeSpace_IsKnownForALocalFolder_AndNeverThrowsForANetworkPath()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.True(BinderBackupRunner.FreeBytes(_b.Dir) > 0);
        Assert.Null(BinderBackupRunner.FreeBytes(@"\\localhost\decosop-no-such-share\Binder"));
    }

    // ---- helpers ----

    private IHost Build(BinderBackupOptions options, Func<BinderBackupRunner> runner)
        => new HostBuilder()
            .ConfigureLogging(l => l.ClearProviders().AddProvider(_log))
            .ConfigureServices(s => s
                .Configure<BinderBackupOptions>(o => (o.Folder, o.Keep, o.IntervalHours) = (options.Folder, options.Keep, options.IntervalHours))
                .AddSingleton(runner)
                .AddSingleton<TimeProvider>(new FastClock())
                .AddSingleton<BinderBackupStatus>()
                .AddHostedService<BinderBackupBackgroundService>())
            .Build();

    private async Task UntilAsync(Func<bool> done)
    {
        for (var i = 0; i < 1200 && !done(); i++) await Task.Delay(25);
        Assert.True(done(), "timed out waiting for a scheduled backup run; errors: " + string.Join(" | ", _log.Errors.Distinct()));
    }

    /// <summary>Real time for waiting, a million times faster: 5 minutes and 24 hours pass in milliseconds.</summary>
    private sealed class FastClock : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            => base.CreateTimer(callback, state, Faster(dueTime), Faster(period));

        private static TimeSpan Faster(TimeSpan t)
            => t <= TimeSpan.Zero ? t : TimeSpan.FromMilliseconds(Math.Max(20, t.TotalMilliseconds / 1_000_000));
    }

    /// <summary>A second later each time, so every backup gets its own name.</summary>
    private sealed class StepClock : TimeProvider
    {
        private static long _ticks;
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.Zero).AddSeconds(Interlocked.Increment(ref _ticks));
    }

    private sealed class ErrorLog : ILoggerProvider, ILogger
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _errors = new();
        public IReadOnlyCollection<string> Errors => _errors;
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error) _errors.Enqueue(formatter(state, exception));
        }
        public void Dispose() { }
    }
}
