using Library.Domain;

namespace Library.Application.Queries.GetFileReading;

/// <summary>What the reading pane shows for a synced file: its edit actions and its preview plan.</summary>
public sealed record GetFileReadingQuery(LibraryArea Area, int FileId);

/// <summary>
/// The reading pane for one file. <see cref="Preview"/> is the plan before conversion: an Office
/// file's PDF is made by <c>PreparePreviewCommand</c>, which this query never runs.
/// </summary>
public sealed record FileReading(LibraryItem Item, string FileName, FileKind Kind, PreviewPlan Preview);
