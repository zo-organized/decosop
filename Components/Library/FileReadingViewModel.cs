using Core.Application.Messaging;
using Library.Application.Commands.PreparePreview;
using Library.Application.Queries.GetFileReading;
using Library.Domain;

namespace DecoSOP.Components.Library;

/// <summary>An explicit action button in the reading pane: its label and link.</summary>
public sealed record ReadingAction(string Label, string Href);

/// <summary>What the pane says when there is no preview, and the one choice it puts first.</summary>
public sealed record PreviewNotice(PreviewProblem Problem, string Title, string Text, ReadingAction? MainChoice, bool OffersDownload);

/// <summary>
/// The file viewer's reading pane (spec §7.2, read first): the preview, or the reason there is
/// none, and the edit actions the Library's rules give the file. Opening the pane never launches a
/// desktop app or downloads anything: those happen only when staff press an action.
/// </summary>
public sealed class FileReadingViewModel(
    IQueryHandler<GetFileReadingQuery, FileReading?> reading,
    ICommandHandler<PreparePreviewCommand, PreviewPlan> prepare,
    LibraryLinks links)
{
    private (LibraryArea Area, int FileId)? _file;

    public FileReading? Reading { get; private set; }

    /// <summary>The plan to show now. An Office file's is <see cref="PreviewKind.ConvertedPdf"/> only once its PDF is made.</summary>
    public PreviewPlan? Preview { get; private set; }

    /// <summary>True while an Office file's PDF preview is being made.</summary>
    public bool IsPreparing { get; private set; }

    public IReadOnlyList<ReadingAction> EditActions { get; private set; } = [];

    /// <summary>The pane's one note beside Edit in Word for an SOP waiting for review.</summary>
    public const string ReReviewNoteText =
        "If you change and save the Word file, the Binder copy must be checked against the updated file before it can go live.";

    /// <summary>
    /// The note to show once in the pane, beside the edit actions, or null when the file needs none
    /// (<see cref="LibraryItemRules.NeedsReReviewNote"/>). The no-preview notice does not repeat it.
    /// </summary>
    public string? ReReviewNote => Reading is { } r && LibraryItemRules.NeedsReReviewNote(r.Item) ? ReReviewNoteText : null;

    /// <summary>Loads the pane for a file. Call <see cref="PrepareAsync"/> next to make an Office file's preview.</summary>
    public async Task LoadAsync(LibraryArea area, int fileId, CancellationToken ct = default)
    {
        _file = (area, fileId);
        Reading = await reading.HandleAsync(new GetFileReadingQuery(area, fileId), ct);
        EditActions = Reading?.Item.EditActions.Select(a => new ReadingAction(ActionLabel(a.Kind), links.Href(a.Target))).ToList() ?? [];
        IsPreparing = Reading?.Preview.Kind == PreviewKind.ConvertedPdf;
        Preview = IsPreparing ? null : Reading?.Preview;
    }

    /// <summary>Makes an Office file's PDF preview when the plan needs one; does nothing otherwise.</summary>
    public async Task PrepareAsync(CancellationToken ct = default)
    {
        if (!IsPreparing || _file is not { } f) return;
        var plan = await prepare.HandleAsync(new PreparePreviewCommand(f.Area, f.FileId), ct);
        if (_file != f) return;     // another file was opened meanwhile; its own load decides
        Preview = plan;
        IsPreparing = false;
    }

    /// <summary>The address the pane shows the preview from, or null when there is none to show yet.</summary>
    public string? PreviewSrc => _file is { } f && Preview?.Kind is { } kind
        ? $"/api/{LibraryLinks.AreaSegment(f.Area)}/{f.FileId}/{(kind == PreviewKind.ConvertedPdf ? "preview-pdf" : "preview")}"
        : null;

    public bool ShowsImage => Preview?.Kind == PreviewKind.Original && Reading?.Kind == FileKind.Image;

    /// <summary>When there is no preview: why, and what staff can do instead (opening the file's app first, not a download).</summary>
    public PreviewNotice? Notice => Preview?.Problem is { } problem && Reading is { } r ? NoticeFor(problem, r.Kind, EditActions.FirstOrDefault()) : null;

    public static string ActionLabel(ItemActionKind kind) => kind switch
    {
        ItemActionKind.EditPage => "Edit page",
        ItemActionKind.EditInWord => "Edit in Word",
        ItemActionKind.EditInExcel => "Edit in Excel",
        ItemActionKind.EditInPowerPoint => "Edit in PowerPoint",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>
    /// The explanation for each reason. When the file has a desktop app, opening it there is the
    /// main choice, with the same label as the toolbar's ("Edit in Word"); a download is only offered as a secondary link, and never for
    /// a file that isn't on the server.
    /// </summary>
    public static PreviewNotice NoticeFor(PreviewProblem problem, FileKind kind, ReadingAction? edit)
    {
        var app = AppName(kind);
        var main = edit is null || app is null ? null : edit;
        return problem switch
        {
            PreviewProblem.SourceMissing => new(problem, "The file isn't on the server",
                "The Library lists this file, but it isn't in the synced folder on the server. It may have been moved, renamed or deleted in OneDrive, or still be syncing. Try again in a few minutes; if it stays missing, ask whoever looks after the shared folders.",
                null, OffersDownload: false),
            PreviewProblem.ConverterMissing => new(problem, "No preview on this server",
                $"Previews of {app ?? "Office"} files are made by LibreOffice, which isn't installed on the server. The file itself is fine.",
                main, OffersDownload: true),
            PreviewProblem.Unreadable => new(problem, "This file couldn't be previewed",
                $"The server couldn't read this file to make a preview. It may be damaged, password-protected, or not really a{(app is "Excel" ? "n" : "")} {app ?? "Office"} file.",
                main, OffersDownload: true),
            _ => new(problem, "No preview for this kind of file",
                "The Library previews Word, Excel, PowerPoint, PDF and picture files. Download it to open it on your computer.",
                null, OffersDownload: true),
        };
    }

    private static string? AppName(FileKind kind) => kind switch
    {
        FileKind.Word => "Word",
        FileKind.Workbook => "Excel",
        FileKind.Presentation => "PowerPoint",
        _ => null,
    };
}
