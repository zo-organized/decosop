using DecoSOP.Data;
using DecoSOP.Models;
using Microsoft.EntityFrameworkCore;

namespace DecoSOP.Services.Online;

/// <summary>
/// The Binder's page writes, on a context the caller supplies and inside whatever transaction
/// the caller has open. Shared by <see cref="OnlineBinderService"/> (Docs pages) and the Sop
/// module's page store (SOP pages), so both follow exactly the same rules: sanitising, the
/// version check, keeping the previous content as a version, and the 50-version limit.
/// Nothing here commits a transaction or notifies; callers do that after they commit.
/// </summary>
internal static class OnlinePageWrites
{
    /// <summary>Older versions kept per page. Enough to undo any realistic run of bad edits.
    /// Applies to ordinary page history only; official SOP versions live in their own table.</summary>
    public const int MaxVersionsPerPage = 50;

    public static async Task<OnlinePage> CreateAsync(OnlineDbContext db, string module, int? sectionId,
        string title, string html, string? savedBy, DateTime now)
    {
        if (!OnlineModule.IsValid(module)) throw new ArgumentException($"Unknown module '{module}'.");
        title = OnlineBinderService.ValidateName(title, "Title");
        var clean = CleanHtml(html);
        await RequireSectionAsync(db, module, sectionId);

        var maxSort = await db.Pages.Where(p => p.Module == module && p.SectionId == sectionId)
            .MaxAsync(p => (int?)p.SortOrder) ?? -1;
        var page = new OnlinePage
        {
            Module = module, SectionId = sectionId, Title = title, Html = clean,
            SortOrder = maxSort + 1, Version = 1, CreatedAt = now, UpdatedAt = now, SavedBy = savedBy
        };
        db.Pages.Add(page);
        await db.SaveChangesAsync();
        return page;
    }

    /// <summary>
    /// Save content and location. Returns Conflict (with the current page) when the page is no
    /// longer at <paramref name="expectedVersion"/> and <paramref name="overwrite"/> is not set.
    /// ContentChanged is false when only the location changed, or nothing did.
    /// </summary>
    public static async Task<(OnlineSaveResult Result, bool ContentChanged)> SaveAsync(OnlineDbContext db, int id,
        int? sectionId, string title, string html, int expectedVersion, bool overwrite, string? savedBy)
    {
        title = OnlineBinderService.ValidateName(title, "Title");
        var clean = CleanHtml(html);

        var page = await db.Pages.FirstOrDefaultAsync(p => p.Id == id && p.DeletedAt == null);
        if (page is null) return (new OnlineSaveResult(OnlineSaveStatus.NotFound, null), false);
        if (page.Version != expectedVersion && !overwrite)
            return (new OnlineSaveResult(OnlineSaveStatus.Conflict, page), false);

        await RequireSectionAsync(db, page.Module, sectionId);

        var contentChanged = page.Title != title || page.Html != clean;
        var moved = page.SectionId != sectionId;
        if (!contentChanged && !moved)
            return (new OnlineSaveResult(OnlineSaveStatus.Saved, page), false);

        if (contentChanged)
        {
            db.PageVersions.Add(new OnlinePageVersion
            {
                PageId = page.Id, Version = page.Version, Title = page.Title, Html = page.Html,
                SavedAt = page.UpdatedAt, SavedBy = page.SavedBy
            });
        }

        if (moved)
        {
            page.SortOrder = (await db.Pages.Where(p => p.Module == page.Module && p.SectionId == sectionId)
                .MaxAsync(p => (int?)p.SortOrder) ?? -1) + 1;
            page.SectionId = sectionId;
        }

        page.Title = title;
        page.Html = clean;
        page.Version++;
        page.UpdatedAt = DateTime.UtcNow;
        page.SavedBy = savedBy;
        await db.SaveChangesAsync();

        await PruneVersionsAsync(db, page.Id);
        return (new OnlineSaveResult(OnlineSaveStatus.Saved, page), contentChanged);
    }

    /// <summary>Soft delete. False if the page was already gone.</summary>
    public static async Task<bool> DeleteAsync(OnlineDbContext db, int id, DateTime now)
    {
        var page = await db.Pages.FirstOrDefaultAsync(p => p.Id == id && p.DeletedAt == null);
        if (page is null) return false;
        page.DeletedAt = now;
        await db.SaveChangesAsync();
        return true;
    }

    private static string CleanHtml(string? html)
    {
        if (html is not null && html.Length > OnlineHtml.MaxHtmlChars)
            throw new ArgumentException("This page is too large to save. Try using fewer or smaller pasted images.");
        return OnlineHtml.Sanitize(html);
    }

    private static async Task RequireSectionAsync(OnlineDbContext db, string module, int? sectionId)
    {
        if (sectionId is int sid && !await db.Sections.AnyAsync(s => s.Id == sid && s.Module == module))
            throw new InvalidOperationException("The chosen folder no longer exists. Pick another location.");
    }

    private static async Task PruneVersionsAsync(OnlineDbContext db, int pageId)
    {
        var stale = await db.PageVersions.Where(v => v.PageId == pageId)
            .OrderByDescending(v => v.Version).Skip(MaxVersionsPerPage)
            .Select(v => v.Id).ToListAsync();
        if (stale.Count > 0)
            await db.PageVersions.Where(v => stale.Contains(v.Id)).ExecuteDeleteAsync();
    }
}
