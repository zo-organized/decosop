namespace Sop.Application.Commands.RetireSop;

/// <summary>
/// The only way to delete an SOP page: the SOP is retired, the page is hidden (soft delete) and
/// every official version is kept. A pre-pilot page with no SOP record is retired the same way,
/// with a record made so the retirement is on file.
/// </summary>
public sealed record RetireSopCommand(int PageId, string? RetiredBy);
