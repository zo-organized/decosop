using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.ConfirmArchiveBatch;

public sealed class ConfirmArchiveBatchCommandHandler(
    ISopUnitOfWork uow, ISopReader reader, IArchiveLocations archive, TimeProvider clock)
    : ICommandHandler<ConfirmArchiveBatchCommand, ConfirmArchiveResult>
{
    public async Task<ConfirmArchiveResult> HandleAsync(ConfirmArchiveBatchCommand command, CancellationToken ct = default)
    {
        var batch = await reader.GetBatchAsync(command.BatchId, ct);
        if (batch is null) return new([], "That archive batch does not exist.");

        // File checks first, outside the write lock.
        var outcomes = new Dictionary<int, ArchiveMoveOutcome>();
        var evidence = new Dictionary<int, (string Path, ArchiveVerification How)>();
        foreach (var move in command.Moves)
        {
            var entry = batch.Entries.FirstOrDefault(e => e.ArchiveEntryId == move.ArchiveEntryId);
            var (how, reason) = entry is null ? (null, "That file is not in this batch.") : await CheckAsync(entry, move, ct);
            if (how is { } verified) evidence[move.ArchiveEntryId] = (Normalize(move.ArchivedRelativePath), verified);
            outcomes[move.ArchiveEntryId] = new(move.ArchiveEntryId, how is not null, reason);
        }

        await using (var scope = await uow.BeginAsync(ct))
        {
            var tracked = await scope.Sops.GetBatchAsync(command.BatchId, ct);
            if (tracked is null) return new([], "That archive batch does not exist.");
            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var (entryId, (path, how)) in evidence)
            {
                var entry = tracked.Entries.Single(e => e.ArchiveEntryId == entryId);
                if (entry.Status == ArchiveEntryStatus.Verified) continue;   // a retry: counted once
                if (entry.Status == ArchiveEntryStatus.Superseded)   // reconciled while the files were being checked
                {
                    outcomes[entryId] = new(entryId, false, Superseded);
                    continue;
                }
                var sop = await scope.Sops.GetByIdAsync(entry.SopId, ct);
                if (sop is null || sop.State != SopState.Official || sop.IsArchived)
                {
                    outcomes[entryId] = new(entryId, false, "This SOP is no longer an official SOP waiting for its Word original to be archived.");
                    continue;
                }
                // The fingerprint archived against must still be the SOP's reviewed or reconciled one,
                // with no Word change waiting for a decision.
                if (sop.Exception == SourceProblem.Changed || !SopRecord.SameHash(sop.ArchiveCheckHash, entry.ExpectedHash))
                {
                    outcomes[entryId] = new(entryId, false, "The Word file changed after go-live: incorporate or decline the change, then prepare a new batch.");
                    continue;
                }
                entry.Verify(path, how, now, command.ConfirmedBy);
                sop.Archived(path, now, tracked.ArchiveBatchId);
                await scope.Sops.UpdateAsync(sop, ct);
            }
            await scope.Sops.UpdateBatchAsync(tracked, ct);
            await scope.CommitAsync(ct);
        }
        return new(command.Moves.Select(m => outcomes[m.ArchiveEntryId]).ToList());
    }

    public const string Superseded = "This entry was superseded: the Word file changed and the change was reconciled. Use the new batch for this SOP.";

    private async Task<(ArchiveVerification?, string?)> CheckAsync(ArchiveEntry entry, ArchiveMove move, CancellationToken ct)
    {
        var path = Normalize(move.ArchivedRelativePath);
        if (entry.Status == ArchiveEntryStatus.Superseded) return (null, Superseded);
        if (entry.Status == ArchiveEntryStatus.Verified)
            return string.Equals(entry.ArchivedPath, path, StringComparison.OrdinalIgnoreCase)
                ? (entry.Verification, null)
                : (null, $"Already confirmed at {entry.ArchivedPath}; a different place was given.");
        if (path.Length == 0 || path.Split('/').Any(p => p is ".." or "."))
            return (null, "Give the place in the archive folder, for example Surgery/Sterilization.docx.");
        if (!string.Equals(Path.GetExtension(path), Path.GetExtension(entry.SourceRelativePath), StringComparison.OrdinalIgnoreCase))
            return (null, "That is not the same kind of file as the Word original.");

        switch (await archive.SourcePresenceAsync(entry.SourceRelativePath, ct))
        {
            case SourcePresence.Present:
                return (null, "The Word file is still in the synced SOP folder: move it first, and wait for the sync.");
            case SourcePresence.Unreadable:
                return (null, "The synced SOP folder cannot be read, so it is not known whether the Word file is gone. Try again later.");
        }

        SourceFileHash? copy;
        try { copy = await archive.HashInArchiveAsync(path, ct); }
        catch (ArgumentException) { return (null, "That place is outside the archive folder."); }

        return copy?.Status switch
        {
            SourceFileStatus.Found when SopRecord.SameHash(copy.Sha256, entry.ExpectedHash) => (ArchiveVerification.HashMatched, null),
            SourceFileStatus.Found => (null, "The file in the archive is not the reviewed (or reconciled) Word original."),
            SourceFileStatus.Missing => (null, "There is no file at that place in the archive."),
            _ => (null, "The archive folder cannot be read, so this move cannot be verified yet. Try again later."),
        };
    }

    private static string Normalize(string path) => path.Trim().Replace('\\', '/').Trim('/');
}
