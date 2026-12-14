using DecoSOP.Data;
using DecoSOP.Services;
using DecoSOP.Services.Library;
using DecoSOP.Services.Online;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sop.Application.Abstractions;
using Sop.Application.Commands.ConfirmArchiveBatch;
using Sop.Application.Commands.PrepareArchiveBatch;
using Sop.Domain;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>Tests that set the app's static folder settings: run on their own, never beside another test.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AppFolderSettings { public const string Name = "app folder settings"; }

/// <summary>
/// The file adapters exactly as Program.cs registers them (built by DI from the app's settings),
/// with the configured SOP folder offline. The upload folder's fallback used to turn an offline
/// folder into an empty one, so an original that never moved was confirmed as archived.
/// </summary>
[Collection(AppFolderSettings.Name)]
public sealed class OfflineSopFolderTests : IDisposable
{
    private const string Original = "Dept/A.docx";
    private readonly SopBinder _b = new();
    private readonly (string? Root, string Data, string Fallback) _before = (SopFileService.SyncRoot, SopFileService.DataDirectory, SopFileService.FallbackDirName);
    private readonly ServiceProvider _app;

    public OfflineSopFolderTests()
    {
        SopFileService.SyncRoot = _b.Root;
        SopFileService.DataDirectory = _b.Dir;
        SopFileService.FallbackDirName = "sop-uploads";
        Directory.CreateDirectory(Path.Combine(_b.Dir, "sop-uploads"));   // the app makes this at start-up
        _app = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection([new("Archive:Root", ArchiveRoot)]).Build())
            .AddSingleton<IDbContextFactory<AppDbContext>>(_b.CatalogDb)
            .AddSingleton<IArchiveLocations, ArchiveFolder>()
            .AddScoped<CatalogSourceFiles>()
            .AddScoped<ISourceFileCatalog>(sp => sp.GetRequiredService<CatalogSourceFiles>())
            .BuildServiceProvider();
    }

    public void Dispose()
    {
        (SopFileService.SyncRoot, SopFileService.DataDirectory, SopFileService.FallbackDirName) = _before;
        _app.Dispose();
        _b.Dispose();
    }

    private string ArchiveRoot => Path.Combine(_b.Dir, "Archive");
    private string OriginalPath => Path.Combine(_b.Root, "Dept", "A.docx");

    [Fact]
    public async Task AnOfflineSopFolder_KeepsTheEntryPending_AndARetryConfirmsOnceTheOriginalIsReallyGone()
    {
        var (sop, batch, entry) = await LiveAndBatchedAsync();
        var adapter = _app.GetRequiredService<IArchiveLocations>();
        var confirm = _b.ConfirmArchive(adapter);
        var move = new ConfirmArchiveBatchCommand(batch, [new ArchiveMove(entry, Original)], "Pat");
        Directory.CreateDirectory(Path.Combine(ArchiveRoot, "Dept"));
        File.Copy(OriginalPath, Path.Combine(ArchiveRoot, "Dept", "A.docx"));   // a matching copy; the original never moved
        Assert.Equal(SourcePresence.Present, await adapter.SourcePresenceAsync(Original));

        Directory.Move(_b.Root, _b.Root + "-offline");
        Assert.Equal(SourcePresence.Unreadable, await adapter.SourcePresenceAsync(Original));
        Assert.False((await confirm.HandleAsync(move)).Moves[0].Verified);
        Assert.Null((await _b.Reader.GetByIdAsync(sop))!.ArchivedAt);
        var waiting = (await _b.Reader.GetBatchAsync(batch))!.Entries.Single();
        Assert.Equal((entry, ArchiveEntryStatus.Pending), (waiting.ArchiveEntryId, waiting.Status));

        // Back online: the original is still there, so still not archived.
        Directory.Move(_b.Root + "-offline", _b.Root);
        Assert.False((await confirm.HandleAsync(move)).Moves[0].Verified);
        Assert.Null((await _b.Reader.GetByIdAsync(sop))!.ArchivedAt);

        // Readable and genuinely gone: the same entry confirms.
        File.Delete(OriginalPath);
        Assert.True((await confirm.HandleAsync(move)).Moves[0].Verified);
        var archived = (await _b.Reader.GetByIdAsync(sop))!;
        Assert.NotNull(archived.ArchivedAt);
        Assert.Equal(batch, archived.ArchiveBatch);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task WithNoSyncedFolderConfigured_NoOriginalIsEverTakenAsGone(string? root)
    {
        SopFileService.SyncRoot = root;   // the local upload folder is there, and empty
        Assert.Equal(SourcePresence.Unreadable, await _app.GetRequiredService<IArchiveLocations>().SourcePresenceAsync(Original));
    }

    [Fact]
    public async Task TheCatalogAdapter_SaysUnreadableWhileTheFolderIsOffline_AndMissingOnlyWhenTheFileIsGone()
    {
        var (sopId, _, _) = await LiveAndBatchedAsync();
        var file = (await _b.Reader.GetByIdAsync(sopId))!.SourceCatalogId!.Value;
        using var scope = _app.CreateScope();
        var catalog = scope.ServiceProvider.GetRequiredService<ISourceFileCatalog>();
        Assert.Equal(SourceFileStatus.Found, (await catalog.HashAsync(file)).Status);

        Directory.Move(_b.Root, _b.Root + "-offline");
        Assert.Equal(SourceFileHash.Unreadable, await catalog.HashAsync(file));

        Directory.Move(_b.Root + "-offline", _b.Root);
        File.Delete(OriginalPath);
        Assert.Equal(SourceFileHash.Missing, await catalog.HashAsync(file));
    }

    private async Task<(int Sop, int Batch, int Entry)> LiveAndBatchedAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OriginalPath)!);
        await File.WriteAllBytesAsync(OriginalPath, SopBinder.Docx("Wear gloves"));
        await _b.SyncAsync();
        Assert.Equal(0, await WordImporter.RunAsync(["import-online", _b.Root, "--sop-root", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]));
        var sop = (await _b.Reader.GetBySourcePathAsync(Original))!.SopId;
        Assert.True((await _b.ReviewAsync(sop)).Succeeded);
        Assert.True((await _b.GoLiveAsync(sop)).Succeeded);
        var prepared = await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k1", "Pat"));
        var batch = (await _b.Reader.GetBatchAsync(prepared.BatchId!.Value))!;
        return (sop, batch.ArchiveBatchId, batch.Entries.Single().ArchiveEntryId);
    }
}
