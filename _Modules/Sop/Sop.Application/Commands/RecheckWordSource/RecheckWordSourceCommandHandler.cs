using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.RecheckWordSource;

public sealed class RecheckWordSourceCommandHandler(ISopUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<RecheckWordSourceCommand, WordSourceRecheck>
{
    public const string FlaggedBy = "Word import";

    public async Task<WordSourceRecheck> HandleAsync(RecheckWordSourceCommand command, CancellationToken ct = default)
    {
        await using var scope = await uow.BeginAsync(ct);
        var sop = await scope.Sops.GetByIdAsync(command.SopId, ct)
                  ?? throw new InvalidOperationException("That SOP no longer exists.");
        if (sop.State == SopState.Retired) return WordSourceRecheck.Retired;
        if (sop.State == SopState.NotSop) return WordSourceRecheck.NotAnSop;
        if (SopRecord.SameHash(sop.CurrentConvertedHash, command.Sha256)) return WordSourceRecheck.Unchanged;

        var now = clock.GetUtcNow().UtcDateTime;
        if (!sop.IsWorkingCopy)
        {
            // Official: the Binder page is never overwritten after publish (§6.6). Record the reason once.
            if (sop.Exception != SourceProblem.Changed) sop.RecordSourceProblem(SourceProblem.Changed, now);
            await scope.Sops.UpdateAsync(sop, ct);
            await scope.CommitAsync(ct);
            return WordSourceRecheck.ChangedOfficialKept;
        }

        if (command.ConvertedHtml is null)
        {
            if (sop.State != SopState.Flagged) sop.Flag(now, FlaggedBy);
            if (sop.Exception != SourceProblem.Changed) sop.RecordSourceProblem(SourceProblem.Changed, now);
            await scope.Sops.UpdateAsync(sop, ct);
            await scope.CommitAsync(ct);
            return WordSourceRecheck.ChangedFlaggedForReview;
        }

        // Before go-live: the new conversion becomes a new version of the same working copy. The
        // earlier version stays in the page's history, so a reviewer's hand fixes can be copied across.
        var page = await scope.Pages.GetPageAsync(sop.PageId, ct)
                   ?? throw new InvalidOperationException("This SOP's working copy no longer exists.");
        var saved = await scope.Pages.SavePageAsync(page.PageId, page.SectionId, page.Title, command.ConvertedHtml,
            page.Version, overwrite: false, FlaggedBy, ct);
        if (saved.Status != PageSaveStatus.Saved)
            throw new InvalidOperationException("The working copy changed while it was being converted again. Run the importer again.");
        sop.Reconverted(command.Sha256, now, FlaggedBy);
        await scope.Sops.UpdateAsync(sop, ct);
        await scope.CommitAsync(ct);
        return WordSourceRecheck.ChangedConvertedAgain;
    }
}
