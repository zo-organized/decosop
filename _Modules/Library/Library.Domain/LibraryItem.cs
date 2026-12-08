namespace Library.Domain;

/// <summary>What kind of item a row is, from the stored state (spec §7.2).</summary>
public enum LibraryItemType
{
    /// <summary>An Official SOP's Binder page.</summary>
    OfficialSop,

    /// <summary>A Binder SOP page with no SOP record: read-only, retire only (D15).</summary>
    PrePilotSop,

    /// <summary>The Word original of an Imported or Flagged SOP (its working copy is in Review imports).</summary>
    SopAwaitingReview,

    /// <summary>A Docs Binder page (D11).</summary>
    DocPage,

    WordFile,
    Workbook,
    Presentation,
    Pdf,
    Image,
    OtherFile,
}

public enum ItemOrigin
{
    BinderPage,
    SyncedFile,
}

/// <summary>A page or file's identity: page IDs and catalog file IDs are separate numbers.</summary>
public sealed record ItemRef(ItemOrigin Origin, int Id);

/// <summary>A Binder page, with the state of its SOP record if it has one, and whether it has no content (<see cref="PageBody"/>).</summary>
public sealed record BinderPage(
    int PageId, string Title, LibraryArea Area, SectionPath Section, SopStanding Sop, int? SourceFileId, bool IsEmpty = false)
{
    public ItemRef Ref => new(ItemOrigin.BinderPage, PageId);
}

/// <summary>A synced file from the catalog, with the state of the SOP imported from it, if any.</summary>
public sealed record SyncedFile(
    int FileId, string Title, string FileName, string RelativePath, LibraryArea Area, SectionPath Section,
    SopStanding Sop, int? SopPageId)
{
    public ItemRef Ref => new(ItemOrigin.SyncedFile, FileId);
    public FileKind Kind => FileKinds.FromFileName(FileName);
}

/// <summary>
/// One item of the Library: what it is, where selecting it opens it to read
/// (<see cref="Destination"/>), and the edit actions its reading pane offers
/// (<see cref="EditActions"/>). A row never shows an edit action itself.
/// <see cref="IsEmpty"/> marks a Binder page with no content yet ("Empty").
/// </summary>
public sealed record LibraryItem(
    ItemRef Ref, string Title, SectionPath Section, LibraryItemType Type,
    ItemTarget Destination, IReadOnlyList<ItemAction> EditActions, bool IsEmpty = false);
