using Library.Domain;

namespace Library.Application.Queries.GetSectionTree;

/// <summary>The left-hand tree of an area: synced folders and Binder sections merged by full path.</summary>
public sealed record GetSectionTreeQuery(LibraryArea Area);
