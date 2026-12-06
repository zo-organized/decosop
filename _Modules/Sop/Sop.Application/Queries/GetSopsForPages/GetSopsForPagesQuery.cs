namespace Sop.Application.Queries.GetSopsForPages;

/// <summary>The SOP records behind these Binder pages (pages without one are simply absent).</summary>
public sealed record GetSopsForPagesQuery(IReadOnlyCollection<int> PageIds);
