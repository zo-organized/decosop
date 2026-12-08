using Library.Domain;

namespace Library.Application.Queries.GetSectionContents;

/// <summary>
/// Everything in a section and its subsections, for the middle column: Binder pages and synced
/// files, each with its type, destination and buttons. Reads only.
/// </summary>
public sealed record GetSectionContentsQuery(SectionKey Section);
