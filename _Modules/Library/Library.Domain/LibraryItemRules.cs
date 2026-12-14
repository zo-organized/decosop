namespace Library.Domain;

/// <summary>
/// The Library's rules for what an item is, where it opens and how it is edited (spec §6.1, §6.2,
/// §7.2), decided from stored state alone. Browsing, search and lists all use
/// <see cref="DestinationOf(BinderPage)"/> and <see cref="DestinationOf(SyncedFile)"/>, so the same
/// item always opens in the same place.
/// <para>
/// Read first: every destination is a place to read (a Binder page, or the file viewer's preview),
/// never the editor, a desktop app or a download. Editing is an explicit action inside that
/// reading pane (<see cref="EditActionsOf(SyncedFile)"/>, and Edit page on a page).
/// </para>
/// </summary>
public static class LibraryItemRules
{
    /// <summary>
    /// A page opens itself, except an unaccepted import's working copy: staff are sent to its Word
    /// original, and the working copy is reached only through Review imports. A retired SOP's page
    /// opens as retired.
    /// </summary>
    public static ItemTarget DestinationOf(BinderPage page)
        => DestinationOfPage(page.Area, page.PageId, page.Sop, page.SourceFileId);

    /// <summary>
    /// A file opens in the viewer, except an Official SOP's Word original (that opens the official
    /// page) and a retired SOP's Word original (that opens as retired).
    /// </summary>
    public static ItemTarget DestinationOf(SyncedFile file)
        => DestinationOfFile(file.Area, file.FileId, file.Sop, file.SopPageId);

    /// <inheritdoc cref="DestinationOf(BinderPage)"/>
    public static ItemTarget DestinationOfPage(LibraryArea area, int pageId, SopStanding sop, int? sourceFileId)
    {
        if (IsRetired(area, sop)) return new RetiredSopTarget(area, new ItemRef(ItemOrigin.BinderPage, pageId));
        // A form's hidden working copy (Not an SOP): an old link opens the Word file it came from.
        if (area == LibraryArea.Sops && sop == SopStanding.NotSop && sourceFileId is int form) return new FileTarget(LibraryArea.Sops, form);
        return area == LibraryArea.Sops && sop.IsAwaitingReview()
            ? sourceFileId is int file ? new FileTarget(LibraryArea.Sops, file) : ReviewImportsTarget.Instance
            : new PageTarget(area, pageId);
    }

    /// <inheritdoc cref="DestinationOf(SyncedFile)"/>
    public static ItemTarget DestinationOfFile(LibraryArea area, int fileId, SopStanding sop, int? sopPageId)
    {
        if (IsRetired(area, sop)) return new RetiredSopTarget(area, new ItemRef(ItemOrigin.SyncedFile, fileId));
        return IsOfficialSource(area, sop, sopPageId)
            ? new PageTarget(LibraryArea.Sops, sopPageId!.Value)
            : new FileTarget(area, fileId);
    }

    /// <summary>
    /// Whether browsing, search and lists show an item that opens here. A retired SOP is hidden
    /// everywhere; only an old link or bookmark still reaches it, and that shows the retired notice.
    /// </summary>
    public static bool IsListed(ItemTarget destination) => destination is not RetiredSopTarget;

    /// <summary>
    /// Whether a destination only opens something to read. Every destination the rules give is;
    /// an editor or an Office link is only ever an edit action.
    /// </summary>
    public static bool IsReadOnly(ItemTarget destination) => destination is not (PageEditorTarget or OfficeAppTarget);

    /// <summary>
    /// The reading pane's edit actions for a synced file: its own desktop app for Word, Excel and
    /// PowerPoint files (an SOP waiting for review included, as its Word file is still the official
    /// copy), nothing for PDFs, pictures and other files. A file the viewer doesn't show (an
    /// Official SOP's or a retired SOP's Word original) has none.
    /// </summary>
    public static IReadOnlyList<ItemAction> EditActionsOf(SyncedFile file)
    {
        if (IsRepresentedByOfficialPage(file) || IsRetired(file.Area, file.Sop)) return [];
        return file.Kind switch
        {
            FileKind.Word => [Office(file, ItemActionKind.EditInWord, OfficeApp.Word)],
            FileKind.Workbook => [Office(file, ItemActionKind.EditInExcel, OfficeApp.Excel)],
            FileKind.Presentation => [Office(file, ItemActionKind.EditInPowerPoint, OfficeApp.PowerPoint)],
            _ => [],
        };
    }

    /// <summary>
    /// Whether the reading pane warns, beside Edit in Word, that saving a changed Word file sends the
    /// SOP back to be checked: only for the Word original of an SOP waiting for review, whose Binder
    /// copy was made from the file as it was. Not for an ordinary Word file or an Official SOP's
    /// page. (When the Reviewed state arrives, the same note extends to it.)
    /// </summary>
    public static bool NeedsReReviewNote(LibraryItem item)
        => item.Type == LibraryItemType.SopAwaitingReview && item.EditActions.Any(a => a.Kind == ItemActionKind.EditInWord);

    /// <summary>The page as a browsing row, or null when browsing does not show it (a working copy, or retired).</summary>
    public static LibraryItem? Browse(BinderPage page)
    {
        if (page.Area == LibraryArea.Docs)
            return Row(page, LibraryItemType.DocPage, Edit(page));

        return page.Sop switch
        {
            SopStanding.Official => Row(page, LibraryItemType.OfficialSop, Edit(page)),
            SopStanding.None => Row(page, LibraryItemType.PrePilotSop),
            _ => null,   // Imported/Flagged working copies open only from Review imports; retired SOPs are gone
        };
    }

    /// <summary>
    /// The file as a browsing row, or null when an Official SOP's page stands for it (so an accepted
    /// SOP appears once even while its Word original is still in the catalog), or when it is a
    /// retired SOP's Word original (hidden even while the file is still on disk).
    /// </summary>
    public static LibraryItem? Browse(SyncedFile file)
    {
        if (IsRepresentedByOfficialPage(file) || IsRetired(file.Area, file.Sop)) return null;

        var type = file.Kind switch
        {
            FileKind.Word when file.Area == LibraryArea.Sops && file.Sop.IsAwaitingReview() => LibraryItemType.SopAwaitingReview,
            FileKind.Word => LibraryItemType.WordFile,
            FileKind.Workbook => LibraryItemType.Workbook,
            FileKind.Presentation => LibraryItemType.Presentation,
            FileKind.Pdf => LibraryItemType.Pdf,
            FileKind.Image => LibraryItemType.Image,
            _ => LibraryItemType.OtherFile,
        };
        return new LibraryItem(file.Ref, file.Title, file.Section, type, DestinationOf(file), EditActionsOf(file));
    }

    /// <summary>Retirement belongs to SOP records, so only the SOP area has it (D11).</summary>
    private static bool IsRetired(LibraryArea area, SopStanding sop) => area == LibraryArea.Sops && sop == SopStanding.Retired;

    private static bool IsRepresentedByOfficialPage(SyncedFile file) => IsOfficialSource(file.Area, file.Sop, file.SopPageId);

    private static bool IsOfficialSource(LibraryArea area, SopStanding sop, int? sopPageId)
        => area == LibraryArea.Sops && sop == SopStanding.Official && sopPageId is not null;

    private static ItemAction Edit(BinderPage page) => new(ItemActionKind.EditPage, new PageEditorTarget(page.Area, page.PageId));

    private static ItemAction Office(SyncedFile file, ItemActionKind kind, OfficeApp app)
        => new(kind, new OfficeAppTarget(file.Area, file.FileId, file.FileName, file.RelativePath, app));

    private static LibraryItem Row(BinderPage page, LibraryItemType type, params ItemAction[] actions)
        => new(page.Ref, page.Title, page.Section, type, DestinationOf(page), actions, page.IsEmpty);
}
