using Core.Application.Messaging;
using DecoSOP.Services.Library;
using DecoSOP.Services.Online;
using Sop.Application;
using Sop.Application.Commands.FlagImportedSop;
using Sop.Application.Commands.MarkNotSop;
using Sop.Application.Commands.MarkSopReviewed;
using Sop.Application.Commands.MarkSopsReviewedInSection;
using Sop.Application.Commands.PublishHeldBackSop;
using Sop.Application.Commands.ReimportHeldBackSop;
using Sop.Application.Queries.GetReviewImports;
using Sop.Domain;

namespace DecoSOP.Components.SopWorkflow;

/// <summary>A section's group on Review imports, with what can be done to all of it.</summary>
public sealed record ReviewSectionGroup(int? SectionId, string Name, IReadOnlyList<ReviewImportRow> Rows, bool CanReviewSection);

/// <summary>The working copy open beside the list: the row and the page content, read at the same page version.</summary>
public sealed record OpenWorkingCopy(ReviewImportRow Row, string Html);

/// <summary>
/// Review imports (§6.1, Appendix A 4.02–4.06, 4.10): the only place an unpublished working copy
/// is opened or edited. Before go-live: Mark reviewed (one SOP, or the Imported SOPs of a section),
/// Flag, Not an SOP. After go-live only named holdbacks are here: re-import a changed Word file,
/// review, then Publish, one at a time. Every action sends exactly what the screen showed (page version, Word fingerprint), so a
/// change in between is refused, not overwritten. A workflow boundary, not access control.
/// Laid out like the Library (§7.2): the list selects, the working copy opens beside it, and what can
/// be done to one SOP is offered there, on the copy being read.
/// </summary>
public sealed class ReviewImportsViewModel(
    IQueryHandler<GetReviewImportsQuery, ReviewImports> query,
    ICommandHandler<MarkSopReviewedCommand, SopResult> markReviewed,
    ICommandHandler<MarkSopsReviewedInSectionCommand, SectionReviewResult> markSection,
    ICommandHandler<FlagImportedSopCommand, SopResult> flag,
    ICommandHandler<MarkNotSopCommand, SopResult> notSop,
    ICommandHandler<PublishHeldBackSopCommand, SopResult> publishHeldBack,
    ICommandHandler<ReimportHeldBackSopCommand, SopResult> reimport,
    OnlineBinderService binder,
    CurrentProfile profile)
{
    public ReviewImports? Imports { get; private set; }
    public string? Message { get; private set; }
    public bool Busy { get; private set; }

    /// <summary>The page picked in the list; null when none is.</summary>
    public int? SelectedPageId { get; private set; }

    /// <summary>What the preview shows; null while it loads, or when <see cref="Problem"/> says why it cannot.</summary>
    public OpenWorkingCopy? Open { get; private set; }
    public string? Problem { get; private set; }

    public bool IsSelected(ReviewImportRow r) => r.Sop.PageId == SelectedPageId;

    public bool MigrationClosed => Imports?.MigrationClosed == true;

    public IReadOnlyList<ReviewSectionGroup> Groups => Imports is null ? [] : Imports.Rows
        .GroupBy(r => (r.SectionId, r.Section))
        .OrderBy(g => g.Key.Section, StringComparer.CurrentCultureIgnoreCase)
        .Select(g => new ReviewSectionGroup(g.Key.SectionId, g.Key.Section.Length == 0 ? "(Top level)" : g.Key.Section,
            g.OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList(),
            CanReviewSection: !MigrationClosed && g.Key.SectionId is not null && g.Any(r => r.Sop.State == SopState.Imported)))
        .ToList();

    /// <summary>Unpublished imports whose Word original could not be confirmed (pre-live exceptions).</summary>
    public IReadOnlyList<ReviewImportRow> Exceptions => Imports?.Rows.Where(r => r.Sop.Exception != SourceProblem.None).ToList() ?? [];

    /// <summary>Lists what is waiting and opens the picked SOP's working copy, or none. Reading changes nothing.</summary>
    public async Task SelectAsync(int? pageId)
    {
        SelectedPageId = pageId;
        Open = null;
        Problem = null;
        Message = null;
        await RefreshAsync();
    }

    /// <summary>
    /// Reads the list and the picked page again. Only a page in the list is ever opened. A page saved
    /// between the two reads would show other content than the version its actions send, so the list is
    /// read once more then.
    /// </summary>
    private async Task RefreshAsync()
    {
        var pageId = SelectedPageId;
        for (var attempt = 1; ; attempt++)
        {
            var imports = await query.HandleAsync(new GetReviewImportsQuery());
            var row = pageId is null ? null : imports.Rows.FirstOrDefault(r => r.Sop.PageId == pageId);
            var page = row is null ? null : await binder.GetPageAsync(row.Sop.PageId);
            if (SelectedPageId != pageId) return;   // another SOP was picked meanwhile; that one's own read shows it

            var sameVersion = page?.Version == row?.PageVersion;
            if (!sameVersion && attempt < 2) continue;

            Imports = imports;
            Open = row is not null && page is not null && sameVersion ? new OpenWorkingCopy(row, OnlineHtml.Sanitize(page.Html)) : null;
            Problem = pageId is null || Open is not null ? null
                : row is null ? "This SOP is not waiting for review. Pick another one from the list."
                : "This page was changed while it was being opened. Reload to read it.";
            return;
        }
    }

    public static string StateLabel(ReviewImportRow r) => r.Sop.State switch
    {
        SopState.Reviewed => $"Reviewed by {r.Sop.ReviewedBy ?? "unknown"}",
        SopState.Flagged => r.Sop.FlagReason ?? $"Flagged by {r.Sop.FlaggedBy ?? "unknown"}",
        _ => "Imported",
    };

    public bool CanMarkReviewed(ReviewImportRow r) => r.Sop.State is SopState.Imported or SopState.Flagged && (!MigrationClosed || r.IsHoldback);
    public bool CanFlag(ReviewImportRow r) => r.Sop.State is SopState.Imported or SopState.Reviewed && (!MigrationClosed || r.IsHoldback);
    public bool CanMarkNotSop(ReviewImportRow r) => !MigrationClosed || r.IsHoldback;
    public bool CanPublish(ReviewImportRow r) => MigrationClosed && r.IsHoldback && r.Sop.State == SopState.Reviewed;

    public bool CanReimport(ReviewImportRow r) => MigrationClosed && r.IsHoldback;

    /// <summary>This screen with the working copy open beside the list.</summary>
    public static string SelectHref(int pageId) => $"/review-imports?page={pageId}";

    /// <summary>The working copy on a page of its own, for printing and its history. Opened only from this screen.</summary>
    public static string WorkingCopyHref(ReviewImportRow r) => $"{OfficialCopyLookup.PageHref(r.Sop.PageId)}?review=true";

    public static string FixHref(ReviewImportRow r) => $"{OfficialCopyLookup.PageHref(r.Sop.PageId)}/edit?review=true";

    public Task MarkReviewedAsync(ReviewImportRow r) => RunAsync(async () =>
    {
        var result = await markReviewed.HandleAsync(new MarkSopReviewedCommand(
            r.Sop.SopId, r.PageVersion, r.Sop.ConvertedHash ?? "", await profile.SavedByAsync()));
        return result.Succeeded
            ? $"\"{r.Title}\" is marked reviewed. Staff still read its Word file until go-live."
            : $"\"{r.Title}\" was not marked reviewed. {result.Message}";
    });

    /// <summary>Reviews the section's Imported SOPs as listed now; Flagged ones and changed originals are skipped.</summary>
    public Task ReviewSectionAsync(ReviewSectionGroup group) => RunAsync(async () =>
    {
        if (group.SectionId is not int sectionId) return "This group has no section.";
        var manifest = group.Rows.Where(r => r.Sop.State == SopState.Imported).ToDictionary(r => r.Sop.SopId, r => r.PageVersion);
        var result = await markSection.HandleAsync(new MarkSopsReviewedInSectionCommand(
            sectionId, IncludeSubsections: false, manifest, await profile.SavedByAsync()));
        if (result.Refusal is not null) return result.Refusal;
        return $"Marked {result.Reviewed.Count} reviewed in \"{group.Name}\". Skipped {result.SkippedFlagged.Count} flagged."
               + (result.NotReviewed.Count > 0 ? $" {result.NotReviewed.Count} not reviewed: {string.Join(" ", result.NotReviewed.Select(n => n.Reason).Distinct())}" : "");
    });

    public Task FlagAsync(ReviewImportRow r) => RunAsync(async () =>
    {
        var result = await flag.HandleAsync(new FlagImportedSopCommand(r.Sop.SopId, await profile.SavedByAsync()));
        return result.Succeeded ? $"\"{r.Title}\" is flagged. Use Fix to correct the conversion, then mark it reviewed." : result.Message;
    });

    /// <summary>The confirmation the page asks before marking a form Not an SOP: it names the Word file.</summary>
    public static string NotSopQuestion(ReviewImportRow r)
        => $"Mark \"{r.Sop.SourceRelativePath}\" as Not an SOP? Its Binder working copy is removed; the Word file stays where it is, as an ordinary Word file, and is never published or archived.";

    public Task MarkNotSopAsync(ReviewImportRow r) => RunAsync(async () =>
    {
        var result = await notSop.HandleAsync(new MarkNotSopCommand(r.Sop.SopId, r.PageVersion, await profile.SavedByAsync()));
        return result.Succeeded ? $"\"{r.Title}\" is marked Not an SOP. Its Word file stays an ordinary Word file." : result.Message;
    });

    public static string PublishQuestion(ReviewImportRow r)
        => $"Publish \"{r.Title}\" now? Its reviewed Binder page becomes the official SOP, and staff are sent to it instead of the Word file.";

    public Task PublishHeldBackAsync(ReviewImportRow r) => RunAsync(async () =>
    {
        var result = await publishHeldBack.HandleAsync(new PublishHeldBackSopCommand(
            r.Sop.SopId, r.Sop.ReviewedHash ?? "", r.Sop.ReviewedPageVersion ?? 0, await profile.SavedByAsync()));
        return result.Succeeded ? $"\"{r.Title}\" is now the official SOP." : $"\"{r.Title}\" was not published. {result.Message}";
    });

    public static string ReimportQuestion(ReviewImportRow r)
        => $"Re-import \"{r.Sop.SourceRelativePath}\"? If the Word file changed, its Binder working copy is converted again and any review is cancelled. Corrections made on the working copy are not carried over; the earlier version stays in the page's history. Staff keep reading the Word file.";

    public Task ReimportAsync(ReviewImportRow r) => RunAsync(async () =>
    {
        var result = await reimport.HandleAsync(new ReimportHeldBackSopCommand(
            r.Sop.SopId, r.Sop.ConvertedHash ?? "", r.PageVersion, await profile.SavedByAsync()));
        return !result.Succeeded ? $"\"{r.Title}\" was not re-imported. {result.Message}"
            : result.Message ?? $"\"{r.Title}\" is re-imported. Check the page, then mark it reviewed.";
    });

    private async Task RunAsync(Func<Task<string?>> action)
    {
        Busy = true;
        try
        {
            Message = await action();
            await RefreshAsync();
            // The SOP was published or marked Not an SOP: the message already says so.
            if (SelectedPageId is not null && Imports?.Rows.Any(IsSelected) != true)
            {
                SelectedPageId = null;
                Problem = null;
            }
        }
        finally { Busy = false; }
    }
}
