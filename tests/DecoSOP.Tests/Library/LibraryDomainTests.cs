using Library.Domain;
using Xunit;

namespace DecoSOP.Tests.Library;

/// <summary>The Library's domain rules on their own: no database, no screens.</summary>
public sealed class LibraryDomainTests
{
    private static readonly SectionPath SurgeryForms = SectionPath.Of("Surgery", "Forms");
    private static readonly SectionPath FrontDeskForms = SectionPath.Of("Front desk", "Forms");

    private static BinderPage Page(int id, string title, SectionPath section, SopStanding sop = SopStanding.None,
        int? source = null, LibraryArea area = LibraryArea.Sops) => new(id, title, area, section, sop, source);

    private static SyncedFile File(int id, string name, SectionPath section, SopStanding sop = SopStanding.None,
        int? page = null, LibraryArea area = LibraryArea.Sops)
        => new(id, Path.GetFileNameWithoutExtension(name), name, $"{string.Join('/', section.Segments)}/{name}", area, section, sop, page);

    // ---- sections ----

    [Fact]
    public void SectionsAreIdentifiedByTheirFullPath_IgnoringCase()
    {
        Assert.Equal(SectionPath.Of("Surgery", "Forms"), SectionPath.Of("surgery", " FORMS "));
        Assert.NotEqual(SurgeryForms, FrontDeskForms);
        Assert.Equal(SurgeryForms.Name, FrontDeskForms.Name);
        Assert.NotEqual(new SectionKey(LibraryArea.Sops, SurgeryForms), new SectionKey(LibraryArea.Docs, SurgeryForms));
        Assert.True(SectionPath.Of("Surgery").Contains(SurgeryForms));
        Assert.False(SectionPath.Of("Surgery").Contains(FrontDeskForms));
        Assert.True(SectionPath.Root.Contains(FrontDeskForms));
        Assert.Throws<ArgumentException>(() => SectionPath.Of("Surgery", " "));
    }

    [Fact]
    public void TheTreeMergesSyncedFoldersAndBinderSectionsByPath_AndKeepsTwoFormsFoldersApart()
    {
        var tree = SectionTree.Merge(LibraryArea.Sops,
        [
            new SectionFolder(SectionPath.Of("Surgery"), 1),
            new SectionFolder(SurgeryForms, 2),
            new SectionFolder(FrontDeskForms, 3),       // its parent comes later, from the Binder
            new SectionFolder(SectionPath.Of("SURGERY", "forms")),   // the Binder's copy of Surgery/Forms
            new SectionFolder(SectionPath.Of("Front desk")),
            new SectionFolder(SectionPath.Of("Binder only", "Notes")),
        ]);

        Assert.Equal(["Binder only", "Front desk", "Surgery"], tree.Roots.Select(r => r.Name));
        var surgery = tree.Find(SectionPath.Of("Surgery"))!;
        Assert.Equal(("Forms", 2), (Assert.Single(surgery.Children).Name, surgery.Children[0].CatalogFolderId));
        Assert.Equal(3, tree.Find(FrontDeskForms)!.CatalogFolderId);
        Assert.Null(tree.Find(SectionPath.Of("Binder only"))!.CatalogFolderId);   // added as a parent
        Assert.Equal(6, tree.All.Count());
    }

    // ---- what each item is, and which edit action its reading pane offers (spec §7.2, read first) ----

    [Fact]
    public void AnOfficialSopPage_OpensItself_AndOffersEditPage()
    {
        var item = LibraryItemRules.Browse(Page(7, "Sterilization", SurgeryForms, SopStanding.Official, source: 40))!;
        Assert.Equal(LibraryItemType.OfficialSop, item.Type);
        Assert.Equal(new PageTarget(LibraryArea.Sops, 7), item.Destination);
        Assert.Equal([new ItemAction(ItemActionKind.EditPage, new PageEditorTarget(LibraryArea.Sops, 7))], item.EditActions);
    }

    [Fact]
    public void AnUnacceptedImport_IsShownAsItsWordOriginal_NeverAsItsWorkingCopy()
    {
        foreach (var standing in new[] { SopStanding.Imported, SopStanding.Flagged })
        {
            Assert.Null(LibraryItemRules.Browse(Page(7, "Sterilization", SurgeryForms, standing, source: 40)));

            var original = LibraryItemRules.Browse(File(40, "Sterilization.docx", SurgeryForms, standing, page: 7))!;
            Assert.Equal(LibraryItemType.SopAwaitingReview, original.Type);
            Assert.Equal(new FileTarget(LibraryArea.Sops, 40), original.Destination);
            var edit = Assert.Single(original.EditActions);         // Edit in Word, in the reading pane
            Assert.Equal(ItemActionKind.EditInWord, edit.Kind);
            Assert.Equal(OfficeApp.Word, Assert.IsType<OfficeAppTarget>(edit.Target).App);
        }
    }

    [Fact]
    public void FilesGetTheirEditActionByType_AndPdfsAndPicturesGetNone()
    {
        LibraryItem Browse(string name) => LibraryItemRules.Browse(File(1, name, SurgeryForms))!;
        (LibraryItemType, string) Of(string name) => (Browse(name).Type, string.Join(",", Browse(name).EditActions.Select(a => a.Kind)));

        Assert.Equal((LibraryItemType.Workbook, "EditInExcel"), Of("Log.xlsx"));
        Assert.Equal(OfficeApp.Excel, Assert.IsType<OfficeAppTarget>(Browse("Log.xlsx").EditActions[0].Target).App);
        Assert.Equal((LibraryItemType.WordFile, "EditInWord"), Of("Memo.docx"));
        Assert.Equal((LibraryItemType.Presentation, "EditInPowerPoint"), Of("Induction.pptx"));
        Assert.Equal((LibraryItemType.Pdf, ""), Of("Scan.pdf"));
        Assert.Equal((LibraryItemType.Image, ""), Of("Chart.JPG"));
        Assert.Equal((LibraryItemType.OtherFile, ""), Of("Backup.zip"));

        // Selecting any of them opens the viewer to read, never the app.
        Assert.All(new[] { "Log.xlsx", "Memo.docx", "Induction.pptx", "Scan.pdf", "Chart.JPG", "Backup.zip" },
            n => Assert.Equal(new FileTarget(LibraryArea.Sops, 1), Browse(n).Destination));
    }

    [Fact]
    public void APrePilotPage_IsReadOnly_AndADocsPageUsesTheDocsEditor()
    {
        var prePilot = LibraryItemRules.Browse(Page(3, "Old notes", SurgeryForms))!;
        Assert.Equal(LibraryItemType.PrePilotSop, prePilot.Type);
        Assert.Empty(prePilot.EditActions);
        Assert.Equal(new PageTarget(LibraryArea.Sops, 3), prePilot.Destination);

        var doc = LibraryItemRules.Browse(Page(4, "Holiday rota", SurgeryForms, area: LibraryArea.Docs))!;
        Assert.Equal(LibraryItemType.DocPage, doc.Type);
        Assert.Equal(new PageEditorTarget(LibraryArea.Docs, 4), Assert.Single(doc.EditActions).Target);
    }

    [Fact]
    public void DestinationsComeFromStoredStateAlone()
    {
        // An Official SOP's Word original opens the official page; a working copy opens its original.
        Assert.Equal(new PageTarget(LibraryArea.Sops, 7), LibraryItemRules.DestinationOfFile(LibraryArea.Sops, 40, SopStanding.Official, 7));
        Assert.Equal(new FileTarget(LibraryArea.Sops, 40), LibraryItemRules.DestinationOfPage(LibraryArea.Sops, 7, SopStanding.Flagged, 40));
        Assert.Equal(ReviewImportsTarget.Instance, LibraryItemRules.DestinationOfPage(LibraryArea.Sops, 7, SopStanding.Imported, null));
        // A retired SOP's original (and its page) open as retired, never as the file; Docs never has SOP rules.
        Assert.Equal(new RetiredSopTarget(LibraryArea.Sops, new ItemRef(ItemOrigin.SyncedFile, 40)),
            LibraryItemRules.DestinationOfFile(LibraryArea.Sops, 40, SopStanding.Retired, 7));
        Assert.Equal(new FileTarget(LibraryArea.Docs, 40), LibraryItemRules.DestinationOfFile(LibraryArea.Docs, 40, SopStanding.Official, 7));
    }

    // ---- retired SOPs (spec §6.1) ----

    [Fact]
    public void ARetiredSop_IsHiddenFromBrowsing_AndOpensAsRetiredWithNoOfficeLink()
    {
        var page = Page(7, "Sterilization", SurgeryForms, SopStanding.Retired, source: 40);
        var original = File(40, "Sterilization.docx", SurgeryForms, SopStanding.Retired, page: 7);

        // Hidden from browsing: neither the page nor the Word original is a row, though the file is still catalogued.
        Assert.Null(LibraryItemRules.Browse(page));
        Assert.Null(LibraryItemRules.Browse(original));
        Assert.Empty(SectionContents.Compose(new SectionKey(LibraryArea.Sops, SurgeryForms), [page], [original]).Items);

        // An old link to either opens as retired: never the file viewer, the page or an Office app.
        var fromPage = LibraryItemRules.DestinationOf(page);
        var fromFile = LibraryItemRules.DestinationOf(original);
        Assert.Equal(new RetiredSopTarget(LibraryArea.Sops, new ItemRef(ItemOrigin.BinderPage, 7)), fromPage);
        Assert.Equal(new RetiredSopTarget(LibraryArea.Sops, new ItemRef(ItemOrigin.SyncedFile, 40)), fromFile);
        Assert.False(LibraryItemRules.IsListed(fromPage));
        Assert.False(LibraryItemRules.IsListed(fromFile));
    }

    [Fact]
    public void RetirementIsAboutTheSopRecord_NotTheFileOrTheArea()
    {
        // Another Word file (another catalog ID, no SOP record) at the same path is an ordinary file.
        var newFile = LibraryItemRules.Browse(File(41, "Sterilization.docx", SurgeryForms));
        Assert.Equal((LibraryItemType.WordFile, ItemActionKind.EditInWord), (newFile!.Type, Assert.Single(newFile.EditActions).Kind));
        Assert.True(LibraryItemRules.IsListed(newFile.Destination));

        // Docs has no SOP records (D11): a stray standing there changes nothing.
        Assert.Equal(new FileTarget(LibraryArea.Docs, 40), LibraryItemRules.DestinationOfFile(LibraryArea.Docs, 40, SopStanding.Retired, 7));
        Assert.Equal(new PageTarget(LibraryArea.Docs, 7), LibraryItemRules.DestinationOfPage(LibraryArea.Docs, 7, SopStanding.Retired, null));
    }

    [Fact]
    public void UploadIsOfferedOnlyWhereASyncedFolderCanTakeTheFile()
    {
        var withFolder = SectionContents.Compose(new SectionKey(LibraryArea.Sops, SurgeryForms), [], [], uploadFolderId: 12);
        var binderOnly = SectionContents.Compose(new SectionKey(LibraryArea.Sops, SurgeryForms), [], []);
        var topLevel = SectionContents.Compose(new SectionKey(LibraryArea.Sops, SectionPath.Root), [], [], uploadFolderId: 12);

        Assert.Equal((true, 12), (withFolder.CanUpload, withFolder.UploadFolderId));
        Assert.False(binderOnly.CanUpload);
        Assert.False(topLevel.CanUpload);   // an area's top level is not a folder
    }

    // ---- a section's contents (spec §7.1) ----

    [Fact]
    public void AnAcceptedSopAppearsOnce_EvenWhileItsWordOriginalIsStillCatalogued()
    {
        var key = new SectionKey(LibraryArea.Sops, SurgeryForms);
        var contents = SectionContents.Compose(key,
            [Page(7, "Sterilization", SurgeryForms, SopStanding.Official, source: 40)],
            [File(40, "Sterilization.docx", SurgeryForms, SopStanding.Official, page: 7)]);

        var item = Assert.Single(contents.Items);
        Assert.Equal((LibraryItemType.OfficialSop, new ItemRef(ItemOrigin.BinderPage, 7)), (item.Type, item.Ref));
    }

    [Fact]
    public void TwoFormsFolders_NeverMix_AndSubsectionsAreGroupsAfterTheSection()
    {
        var pages = new[]
        {
            Page(1, "Consent", SurgeryForms, SopStanding.Official),
            Page(2, "Check-in", FrontDeskForms, SopStanding.Official),
            Page(3, "Pre-op", SectionPath.Of("Surgery", "Forms", "Pre-op"), SopStanding.Official),
        };
        var files = new[]
        {
            File(10, "Consent log.xlsx", SurgeryForms),
            File(11, "Sign-in sheet.pdf", FrontDeskForms),
            File(12, "Map.png", SectionPath.Of("Surgery")),
        };

        var surgery = SectionContents.Compose(new SectionKey(LibraryArea.Sops, SurgeryForms), pages, files);
        Assert.Equal(["Consent", "Consent log", "Pre-op"], surgery.Items.Select(i => i.Title));
        Assert.Equal([SurgeryForms, SectionPath.Of("Surgery", "Forms", "Pre-op")], surgery.Groups.Select(g => g.Path));

        var frontDesk = SectionContents.Compose(new SectionKey(LibraryArea.Sops, FrontDeskForms), pages, files);
        Assert.Equal(["Check-in", "Sign-in sheet"], frontDesk.Items.Select(i => i.Title));

        // The same path in the other area is another section.
        Assert.Empty(SectionContents.Compose(new SectionKey(LibraryArea.Docs, SurgeryForms), pages, files).Items);
    }

    [Fact]
    public void AnEmptySectionStillHasItsOwnGroup()
    {
        var contents = SectionContents.Compose(new SectionKey(LibraryArea.Sops, SurgeryForms), [], []);
        Assert.Equal(SurgeryForms, Assert.Single(contents.Groups).Path);
    }

    [Fact]
    public void ASectionKeepsEveryCatalogFolderMergedIntoIt_SoAnOldLinkToAnyOfThemOpensIt()
    {
        var tree = SectionTree.Merge(LibraryArea.Sops,
        [
            new SectionFolder(SectionPath.Of("Surgery"), 4),
            new SectionFolder(SectionPath.Of("surgery"), 9),     // a second row whose name differs only in case
            new SectionFolder(SectionPath.Of("Surgery")),        // the Binder section of the same name
        ]);
        var node = Assert.Single(tree.Roots);
        Assert.Equal(4, node.CatalogFolderId);
        Assert.Equal([4, 9], node.CatalogFolderIds);
    }
}
