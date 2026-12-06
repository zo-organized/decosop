namespace Sop.Application.Commands.ImportWordSop;

/// <summary>
/// The importer's write for one Word file: the Binder page and its Imported SOP record are
/// created together, so a failure leaves neither behind and a re-run can import the file cleanly.
/// Refused when the source (<see cref="SourceRelativePath"/>) already has an SOP record.
/// <see cref="SourceHash"/> must be the hash of the exact bytes the HTML was converted from.
/// </summary>
public sealed record ImportWordSopCommand(
    int? SectionId, string Title, string Html, DateTime CreatedAt,
    string SourceRelativePath, int? SourceCatalogId, string SourceHash,
    long SourceSize, DateTime SourceModifiedAt);
