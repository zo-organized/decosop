namespace Sop.Application.Queries.GetRetiredSops;

/// <summary>
/// Every retired SOP record. A retired SOP's page is gone from the Binder, but its record keeps
/// the page ID and the Word file's catalog ID, so old links to either can be recognised.
/// </summary>
public sealed record GetRetiredSopsQuery;
