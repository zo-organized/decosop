using Core.Application.Messaging;
using Sop.Application.Abstractions;

namespace Sop.Application.Commands.MarkSopReviewed;

public sealed class MarkSopReviewedCommandHandler(ISopUnitOfWork uow, ISopReader reader, ISourceFileCatalog catalog, TimeProvider clock)
    : ICommandHandler<MarkSopReviewedCommand, SopResult>
{
    public Task<SopResult> HandleAsync(MarkSopReviewedCommand command, CancellationToken ct = default)
        => new SopReviewing(uow, reader, catalog, clock).ReviewAsync(command.SopId, command.ExpectedPageVersion,
            command.ExpectedWordHash, command.ReviewedBy, allowFlagged: true, ct);
}
