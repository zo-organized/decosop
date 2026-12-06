using Core.Application.Messaging;
using DecoSOP.Models;
using DecoSOP.Services.Online;
using DecoSOP.Services.Users;
using Sop.Application;
using Sop.Application.Commands.CreateBinderSop;
using Sop.Application.Commands.RestoreSopVersion;
using Sop.Application.Commands.RetireSop;
using Sop.Application.Commands.SaveSopPage;
using Sop.Application.Queries;
using Sop.Application.Queries.GetSopsForPages;

namespace DecoSOP.Services.Library;

/// <summary>
/// Every page write a screen makes goes through here (spec §6.3). The route is chosen from the
/// STORED page and its SOP record, never from the URL or the selected tab: a page with an SOP
/// record, or any page in the SOP area, goes through the Sop commands; only a Docs page without
/// an SOP record goes to the Binder's own methods. Screens never call the Binder's write methods.
/// </summary>
public sealed class LibraryPageWriter(
    OnlineBinderService binder,
    ICommandHandler<CreateBinderSopCommand, SopResult> createSop,
    ICommandHandler<SaveSopPageCommand, SopResult> saveSop,
    ICommandHandler<RestoreSopVersionCommand, SopResult> restoreSop,
    ICommandHandler<RetireSopCommand, SopResult> retireSop,
    IQueryHandler<GetSopsForPagesQuery, IReadOnlyDictionary<int, SopInfo>> sopsForPages,
    CurrentProfile profile)
{
    /// <summary>New page. In the SOP area this creates an Official, Binder-only SOP.</summary>
    public async Task<OnlinePage> CreateAsync(string module, int? sectionId, string title, string html)
    {
        var by = await profile.SavedByAsync();
        if (module != OnlineModule.Sop) return await binder.CreatePageAsync(module, sectionId, title, html, by);

        var result = await createSop.HandleAsync(new CreateBinderSopCommand(sectionId, title, html, by));
        ThrowIfRefused(result);
        return (await binder.GetPageAsync(result.Page!.PageId))!;
    }

    public async Task<OnlineSaveResult> SaveAsync(int pageId, int? sectionId, string title, string html,
        int expectedVersion, bool overwrite)
    {
        var by = await profile.SavedByAsync();
        if (!await IsSopPageAsync(pageId))
            return await binder.SavePageAsync(pageId, sectionId, title, html, expectedVersion, overwrite, by);

        var result = await saveSop.HandleAsync(new SaveSopPageCommand(pageId, sectionId, title, html, expectedVersion, overwrite, by));
        return await ToSaveResultAsync(result);
    }

    public async Task<OnlineSaveResult> RestoreAsync(int pageId, int versionId)
    {
        var by = await profile.SavedByAsync();
        if (!await IsSopPageAsync(pageId)) return await binder.RestoreVersionAsync(pageId, versionId, by);
        return await ToSaveResultAsync(await restoreSop.HandleAsync(new RestoreSopVersionCommand(pageId, versionId, by)));
    }

    /// <summary>Delete a Docs page, or retire an SOP (its page is hidden, its official versions kept).</summary>
    public async Task DeleteAsync(int pageId)
    {
        if (!await IsSopPageAsync(pageId))
        {
            await binder.DeletePageAsync(pageId);
            return;
        }
        ThrowIfRefused(await retireSop.HandleAsync(new RetireSopCommand(pageId, await profile.SavedByAsync())));
    }

    /// <summary>True when the stored page has an SOP record or sits in the SOP area.</summary>
    public async Task<bool> IsSopPageAsync(int pageId)
    {
        var sops = await sopsForPages.HandleAsync(new GetSopsForPagesQuery([pageId]));
        if (sops.ContainsKey(pageId)) return true;
        var page = await binder.GetPageAsync(pageId);
        return page is null || page.Module == OnlineModule.Sop;   // unknown pages: the stricter route
    }

    private async Task<OnlineSaveResult> ToSaveResultAsync(SopResult result)
    {
        switch (result.Outcome)
        {
            case SopOutcome.Conflict:
                return new OnlineSaveResult(OnlineSaveStatus.Conflict,
                    result.Page is null ? null : await binder.GetPageAsync(result.Page.PageId));
            case SopOutcome.NotFound:
                return new OnlineSaveResult(OnlineSaveStatus.NotFound, null);
            case SopOutcome.Ok:
                return new OnlineSaveResult(OnlineSaveStatus.Saved, await binder.GetPageAsync(result.Page!.PageId));
            default:
                ThrowIfRefused(result);
                return new OnlineSaveResult(OnlineSaveStatus.NotFound, null);
        }
    }

    private static void ThrowIfRefused(SopResult result)
    {
        if (result.Outcome is SopOutcome.Refused or SopOutcome.SourceCheckFailed)
            throw new InvalidOperationException(result.Message ?? "This SOP cannot be changed right now.");
        if (result.Outcome == SopOutcome.NotFound)
            throw new InvalidOperationException(result.Message ?? "This page no longer exists.");
    }
}

/// <summary>The "saved by" label for this browser: the chosen profile, or the PC (spec §6.4, D8).</summary>
public sealed class CurrentProfile(AppUserService users, ClientIdentityService identity)
{
    public async Task<string> SavedByAsync()
        => (await users.GetCurrentAsync())?.Name ?? $"PC {identity.MachineId}";
}
