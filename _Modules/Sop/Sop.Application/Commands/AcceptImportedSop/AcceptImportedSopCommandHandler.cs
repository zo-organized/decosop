using Core.Application.Messaging;
using Sop.Application.Abstractions;

namespace Sop.Application.Commands.AcceptImportedSop;

public sealed class AcceptImportedSopCommandHandler(
    ISopUnitOfWork uow, ISopReader reader, ISourceFileCatalog catalog, ISopNotifier notifier, TimeProvider clock)
    : ICommandHandler<AcceptImportedSopCommand, SopResult>
{
    public async Task<SopResult> HandleAsync(AcceptImportedSopCommand command, CancellationToken ct = default)
    {
        var result = await new SopAcceptance(uow, reader, catalog, clock).AcceptAsync(command.SopId, command.AcceptedBy, ct);
        if (result.Outcome is SopOutcome.Ok or SopOutcome.SourceCheckFailed) await notifier.SopPagesChangedAsync();
        return result;
    }
}
