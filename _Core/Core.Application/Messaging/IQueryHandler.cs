namespace Core.Application.Messaging;

/// <summary>
/// Handles one query: a request that only reads. Same layout and wiring as
/// <see cref="ICommandHandler{TCommand,TResult}"/>.
/// </summary>
public interface IQueryHandler<in TQuery, TResult>
{
    Task<TResult> HandleAsync(TQuery query, CancellationToken ct = default);
}
