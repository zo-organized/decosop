namespace Core.Application.Messaging;

/// <summary>
/// Handles one command: a request that changes state. One handler per command, in the command's
/// own folder (<c>Commands/&lt;Name&gt;/&lt;Name&gt;Command.cs</c> + <c>&lt;Name&gt;CommandHandler.cs</c>).
/// Plain interface, resolved from DI and called directly — no mediator in between.
/// </summary>
public interface ICommandHandler<in TCommand, TResult>
{
    Task<TResult> HandleAsync(TCommand command, CancellationToken ct = default);
}
