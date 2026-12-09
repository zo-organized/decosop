using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.PublishReviewedSops;

public sealed class PublishReviewedSopsCommandHandler(
    ISopUnitOfWork uow, ISopReader reader, ISourceFileCatalog catalog, ISopNotifier notifier, TimeProvider clock)
    : ICommandHandler<PublishReviewedSopsCommand, PublishResult>
{
    public async Task<PublishResult> HandleAsync(PublishReviewedSopsCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.OperationId)) throw new ArgumentException("An operation ID is required.", nameof(command));
        if (await reader.GetMigrationClosureAsync(ct) is { } closed) return await AlreadyClosedAsync(closed, command, ct);

        // Hash every Word file first (file I/O outside the write lock). The Word SOP freeze (§8.4)
        // keeps them still; the transaction below compares everything stored again.
        var seen = new Dictionary<int, SourceObservation>();
        foreach (var item in command.Items)
            if (await reader.GetByIdAsync(item.SopId, ct) is { } sop)
                seen[item.SopId] = await SourceChecks.ObserveAsync(catalog, sop, ct);

        var problems = new List<(int, string)>();
        await using (var scope = await uow.BeginAsync(ct))
        {
            if (await scope.Sops.GetMigrationClosureAsync(ct) is not null)
                return new(PublishOutcome.Refused, [], [], [], SopMessages.MigrationClosed);

            var unpublished = (await scope.Sops.GetUnpublishedImportsAsync(ct)).ToDictionary(s => s.SopId);
            var items = command.Items.ToDictionary(i => i.SopId);
            var heldBack = command.HeldBack.ToHashSet();
            var ready = new List<(SopRecord Sop, SopPage Page)>();

            foreach (var item in command.Items)
            {
                if (heldBack.Contains(item.SopId)) { problems.Add((item.SopId, "Listed both to publish and to hold back.")); continue; }
                if (!unpublished.TryGetValue(item.SopId, out var sop)) { problems.Add((item.SopId, "It is no longer waiting to be published.")); continue; }
                var page = await scope.Pages.GetPageAsync(sop.PageId, ct);
                var observed = seen.GetValueOrDefault(item.SopId) ?? new SourceObservation(SourceProblem.Missing, null);
                var problem = SopPublishing.Problem(sop, page, observed)
                    ?? (sop.ReviewedHash != item.ReviewedHash.ToLowerInvariant() || sop.ReviewedPageVersion != item.ReviewedPageVersion
                        ? "It was reviewed again after the go/no-go screen was read." : null);
                if (problem is not null) problems.Add((item.SopId, problem));
                else ready.Add((sop, page!));
            }

            // Every SOP of the migration is decided: published, or named as held back. One that
            // appeared (or changed) after the go/no-go screen stops the switch (§8.4).
            foreach (var sop in unpublished.Values.Where(s => !items.ContainsKey(s.SopId) && !heldBack.Contains(s.SopId)))
                problems.Add((sop.SopId, "Not on the go/no-go list: neither published nor named as held back."));
            foreach (var id in heldBack.Where(id => !unpublished.ContainsKey(id)))
                problems.Add((id, "Named as held back, but it is not waiting to be published."));

            if (problems.Count > 0)
                return new(PublishOutcome.ReadinessChanged, [], [], problems,
                    "Nothing was published: the go/no-go list no longer matches. Refresh it and decide again.");

            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var (sop, page) in ready)
            {
                await SopPublishing.PublishAsync(scope, sop, page, now, command.PublishedBy, ct);
                await scope.Sops.AddMigrationMemberAsync(MigrationMember.Published(sop.SopId, now), ct);
            }
            foreach (var id in heldBack.Order())
                await scope.Sops.AddMigrationMemberAsync(MigrationMember.HeldBack(id, now), ct);
            await scope.Sops.AddMigrationClosureAsync(MigrationClosure.Close(now, command.PublishedBy, command.OperationId), ct);
            await scope.CommitAsync(ct);
        }

        await notifier.SopPagesChangedAsync();   // only after the commit
        return new(PublishOutcome.Published, command.Items.Select(i => i.SopId).ToList(), command.HeldBack.Order().ToList(), []);
    }

    /// <summary>A retry of the request that closed the migration gets its result; any other request is refused.</summary>
    private async Task<PublishResult> AlreadyClosedAsync(MigrationClosure closed, PublishReviewedSopsCommand command, CancellationToken ct)
    {
        if (closed.OperationId != command.OperationId) return new(PublishOutcome.Refused, [], [], [], SopMessages.MigrationClosed);
        var members = await reader.GetMigrationMembersAsync(ct);
        return new(PublishOutcome.AlreadyPublished,
            members.Where(m => m.Outcome == MigrationOutcome.Published).Select(m => m.SopId).Order().ToList(),
            members.Where(m => m.Outcome != MigrationOutcome.Published).Select(m => m.SopId).Order().ToList(), []);
    }
}
