using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.PrepareArchiveBatch;

public sealed class PrepareArchiveBatchCommandHandler(
    ISopUnitOfWork uow, ISopReader reader, ISourceFileCatalog catalog, TimeProvider clock)
    : ICommandHandler<PrepareArchiveBatchCommand, PrepareArchiveResult>
{
    public async Task<PrepareArchiveResult> HandleAsync(PrepareArchiveBatchCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.RequestKey)) throw new ArgumentException("A request key is required.", nameof(command));
        if (string.IsNullOrWhiteSpace(command.Department)) throw new ArgumentException("Choose a department.", nameof(command));

        if (await reader.GetMigrationClosureAsync(ct) is null)
            return new(null, 0, [], "Word originals are archived only after go-live.");

        // Candidates and their Word files, hashed before the write lock.
        var published = (await reader.GetMigrationMembersAsync(ct)).Where(m => m.WasPublished).Select(m => m.SopId).ToHashSet();
        var candidates = (await reader.GetAllAsync(ct))
            .Where(s => published.Contains(s.SopId) && InDepartment(s, command.Department))
            .Where(s => command.CandidateIds is null || command.CandidateIds.Contains(s.SopId))
            .OrderBy(s => s.SourceRelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var seen = new Dictionary<int, SourceObservation>();
        foreach (var sop in candidates.Where(s => Eligibility(s) is null))
            seen[sop.SopId] = await SourceChecks.ObserveAsync(catalog, sop, ct);

        await using var scope = await uow.BeginAsync(ct);
        if (await scope.Sops.GetBatchByRequestKeyAsync(command.RequestKey, ct) is { } existing)
            return new(existing.ArchiveBatchId, existing.Entries.Count, [], "This batch was already prepared.");

        // Only active (pending) membership blocks a SOP; superseded entries are history.
        var batched = await scope.Sops.GetPendingArchiveSopIdsAsync(candidates.Select(s => s.SopId).ToList(), ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var skipped = new List<ArchiveSkip>();
        var files = new List<(SopRecord, string)>();
        foreach (var candidate in candidates)
        {
            var sop = await scope.Sops.GetByIdAsync(candidate.SopId, ct);
            if (sop is null) continue;
            // The Word file is rechecked, also for a SOP already waiting in a batch: a change made after
            // preparation goes on the exceptions list, to be incorporated or declined, which then
            // supersedes the stale entry. A waiting SOP's original may already be gone (that is the
            // move), so for it only a changed file is recorded.
            var reason = Eligibility(sop);
            var waiting = batched.Contains(sop.SopId);
            if (reason is null)
            {
                var observed = seen.GetValueOrDefault(sop.SopId) ?? new SourceObservation(SourceProblem.Unreadable, null);
                var problem = SourceChecks.ProblemAgainst(observed, sop.ArchiveCheckHash);
                if (problem != SourceProblem.None && (!waiting || problem == SourceProblem.Changed))
                {
                    sop.RecordSourceProblem(problem, now);   // on the exceptions list; the page stays official
                    await scope.Sops.UpdateAsync(sop, ct);
                    reason = problem == SourceProblem.Changed
                        ? "The Word file changed after the SOP went live: incorporate or decline the change first."
                        : SopMessages.Problem(problem);
                }
            }
            if (reason is null && waiting) reason = "Already waiting in an archive batch.";
            if (reason is null && files.Count >= ArchiveBatch.MaxEntries) reason = $"Left for the next batch (at most {ArchiveBatch.MaxEntries}).";
            if (reason is null) files.Add((sop, sop.ArchiveCheckHash!));
            else skipped.Add(new(sop.SopId, sop.SourceRelativePath, reason));
        }

        int? batchId = null;
        if (files.Count > 0)
        {
            var batch = ArchiveBatch.Prepare(command.Department.Trim(), command.RequestKey, now, command.PreparedBy, files);
            await scope.Sops.AddBatchAsync(batch, ct);
            batchId = batch.ArchiveBatchId;
        }
        await scope.CommitAsync(ct);   // the batch, and any problems found
        return new(batchId, files.Count, skipped, files.Count == 0 ? "No Word original in this department is ready to archive." : null);
    }

    /// <summary>Path under the SOP root starts with the department folder.</summary>
    internal static bool InDepartment(SopRecord sop, string department)
        => sop.SourceRelativePath is { } path
           && path.StartsWith(department.Trim().TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Why this SOP cannot be in a batch, before its file is checked; null when it can.</summary>
    internal static string? Eligibility(SopRecord sop) => sop switch
    {
        { State: not SopState.Official } => "It is not an official SOP.",
        { IsArchived: true } => "Its Word original is already archived.",
        { SourceCatalogId: null } => SopMessages.Problem(SourceProblem.NotInCatalog),
        { ArchiveCheckHash: null } => "There is no reviewed fingerprint to check it against.",
        { Exception: SourceProblem.Changed } => "Its Word change is waiting to be incorporated or declined.",
        _ => null,
    };
}
