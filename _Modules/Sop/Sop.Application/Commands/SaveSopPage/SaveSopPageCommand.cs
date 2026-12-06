namespace Sop.Application.Commands.SaveSopPage;

/// <summary>
/// Save an SOP page, including "save anyway" over a conflicting edit (<see cref="Overwrite"/>)
/// and moving it to another section. Official: saved and recorded as an official version.
/// Flagged: the reviewer's working copy is saved. Imported, Retired and pre-pilot: refused.
/// </summary>
public sealed record SaveSopPageCommand(
    int PageId, int? SectionId, string Title, string Html,
    int ExpectedVersion, bool Overwrite, string? SavedBy);
