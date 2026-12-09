using Core.Application.Messaging;
using DecoSOP.Services.Library;
using Sop.Application.Commands.PublishReviewedSops;
using Sop.Application.Queries.GetMigrationReadiness;

namespace DecoSOP.Components.SopWorkflow;

/// <summary>
/// The go/no-go screen and Publish (§6.1, Appendix A 4.08–4.09). Every SOP still to decide is
/// either published (only a Ready one) or named as held back; Publish is enabled only once each is
/// decided and the decision is confirmed. The lists sent are exactly the ones on screen; if
/// anything changed since they were read, nothing is published and the screen is refreshed.
/// </summary>
public sealed class GoLiveViewModel(
    IQueryHandler<GetMigrationReadinessQuery, MigrationReadiness> readiness,
    ICommandHandler<PublishReviewedSopsCommand, PublishResult> publish,
    CurrentProfile profile)
{
    private readonly HashSet<int> _heldBack = [];

    public MigrationReadiness? Readiness { get; private set; }
    public string? Message { get; private set; }
    public IReadOnlyList<(int SopId, string Reason)> Problems { get; private set; } = [];
    public bool Busy { get; private set; }
    public bool Confirmed { get; set; }

    /// <summary>One request per screen load, so a retried click publishes once.</summary>
    public string OperationId { get; private set; } = Guid.NewGuid().ToString("N");

    public async Task LoadAsync()
    {
        Readiness = await readiness.HandleAsync(new GetMigrationReadinessQuery());
        _heldBack.Clear();
        foreach (var r in Readiness.Blocked) _heldBack.Add(r.SopId);   // a blocked SOP can only be held back
        Confirmed = false;
        OperationId = Guid.NewGuid().ToString("N");
    }

    public bool IsHeldBack(ReadinessRow r) => _heldBack.Contains(r.SopId);

    /// <summary>A Ready SOP may be held back too; a blocked one cannot be published.</summary>
    public void SetHeldBack(ReadinessRow r, bool held)
    {
        if (!r.IsReady) return;
        if (held) _heldBack.Add(r.SopId); else _heldBack.Remove(r.SopId);
        Confirmed = false;
    }

    public IReadOnlyList<ReadinessRow> ToPublish => Readiness?.Rows.Where(r => r.IsReady && !_heldBack.Contains(r.SopId)).ToList() ?? [];
    public IReadOnlyList<ReadinessRow> HeldBack => Readiness?.Rows.Where(r => _heldBack.Contains(r.SopId)).ToList() ?? [];

    public bool CanPublish => Readiness is { MigrationClosed: false } && ToPublish.Count > 0 && Confirmed && !Busy;

    public string ConfirmQuestion
        => $"Publish {ToPublish.Count} SOP(s) now and hold back {HeldBack.Count}? Staff will be sent to the Binder pages instead of the Word files. This closes the migration and cannot be undone.";

    public static string CategoryLabel(ReadinessCategory c) => c switch
    {
        ReadinessCategory.Ready => "Ready",
        ReadinessCategory.NotReviewed => "Not reviewed",
        ReadinessCategory.Flagged => "Flagged",
        ReadinessCategory.WordChanged => "Word file changed",
        ReadinessCategory.PageChanged => "Page changed",
        ReadinessCategory.Missing => "Word file missing",
        ReadinessCategory.Unreadable => "Word file unreadable",
        _ => "Not in the catalog",
    };

    public async Task PublishAsync()
    {
        if (!CanPublish) return;
        Busy = true;
        try
        {
            var result = await publish.HandleAsync(new PublishReviewedSopsCommand(OperationId,
                ToPublish.Select(r => new PublishItem(r.SopId, r.ReviewedHash!, r.ReviewedPageVersion!.Value)).ToList(),
                HeldBack.Select(r => r.SopId).ToList(), await profile.SavedByAsync()));
            Problems = result.Problems;
            Message = result.Outcome switch
            {
                PublishOutcome.Published or PublishOutcome.AlreadyPublished =>
                    $"Published {result.Published.Count} SOP(s); {result.HeldBack.Count} held back. Staff now read the Binder pages.",
                _ => result.Message,
            };
            await LoadAsync();
        }
        finally { Busy = false; }
    }
}
