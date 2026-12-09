using Core.Application.Messaging;
using DecoSOP.Services.Library;
using Sop.Application.Commands.ConfirmArchiveBatch;
using Sop.Application.Commands.PrepareArchiveBatch;
using Sop.Application.Queries.GetArchiveBatch;
using Sop.Application.Queries.GetArchiveOverview;
using Sop.Domain;

namespace DecoSOP.Components.SopWorkflow;

/// <summary>
/// Archiving the Word originals after go-live (§8.4, Appendix A 4.15–4.17): prepare a batch of at
/// most 40 for one department, download its manifest, move the files in OneDrive by hand, then
/// record where each went. The app never moves a file.
/// </summary>
public sealed class ArchiveViewModel(
    IQueryHandler<GetArchiveOverviewQuery, ArchiveOverview> overview,
    IQueryHandler<GetArchiveBatchQuery, ArchiveManifest?> manifest,
    ICommandHandler<PrepareArchiveBatchCommand, PrepareArchiveResult> prepare,
    ICommandHandler<ConfirmArchiveBatchCommand, ConfirmArchiveResult> confirm,
    CurrentProfile profile)
{
    private string _requestKey = Guid.NewGuid().ToString("N");

    public ArchiveOverview? Overview { get; private set; }
    public ArchiveManifest? Manifest { get; private set; }
    public IReadOnlyList<ArchiveSkip> Skipped { get; private set; } = [];
    public string? Message { get; private set; }
    public bool Busy { get; private set; }

    /// <summary>Where the person says each pending file went, by entry; defaults to its path under the SOP root.</summary>
    public Dictionary<int, string> Destinations { get; } = [];
    public HashSet<int> PersonConfirms { get; } = [];
    public Dictionary<int, string> Outcomes { get; } = [];

    public async Task LoadAsync() => Overview = await overview.HandleAsync(new GetArchiveOverviewQuery());

    public async Task LoadBatchAsync(int batchId)
    {
        Manifest = await manifest.HandleAsync(new GetArchiveBatchQuery(batchId));
        foreach (var r in Manifest?.Rows.Where(r => r.Status == ArchiveEntryStatus.Pending) ?? [])
            Destinations.TryAdd(r.ArchiveEntryId, r.SourceRelativePath);
    }

    public static string CsvHref(int batchId) => $"/api/sop-archive/{batchId}.csv";

    public async Task<int?> PrepareAsync(string department)
    {
        Busy = true;
        try
        {
            var result = await prepare.HandleAsync(new PrepareArchiveBatchCommand(department, null, _requestKey, await profile.SavedByAsync()));
            _requestKey = Guid.NewGuid().ToString("N");
            Skipped = result.Skipped;
            Message = result.Prepared ? $"Batch {result.BatchId} lists {result.Entries} Word original(s)." : result.Message;
            await LoadAsync();
            return result.BatchId;
        }
        finally { Busy = false; }
    }

    public async Task ConfirmAsync()
    {
        if (Manifest is null) return;
        Busy = true;
        try
        {
            var moves = Manifest.Rows.Where(r => r.Status == ArchiveEntryStatus.Pending && !string.IsNullOrWhiteSpace(Destinations.GetValueOrDefault(r.ArchiveEntryId)))
                .Select(r => new ArchiveMove(r.ArchiveEntryId, Destinations[r.ArchiveEntryId], PersonConfirms.Contains(r.ArchiveEntryId)))
                .ToList();
            var result = await confirm.HandleAsync(new ConfirmArchiveBatchCommand(Manifest.BatchId, moves, await profile.SavedByAsync()));
            Outcomes.Clear();
            foreach (var m in result.Moves.Where(m => !m.Verified)) Outcomes[m.ArchiveEntryId] = m.Reason ?? "Not verified.";
            Message = result.Message ?? $"{result.Verified} move(s) verified; {result.Moves.Count - result.Verified} still pending.";
            await LoadBatchAsync(Manifest.BatchId);
        }
        finally { Busy = false; }
    }
}
