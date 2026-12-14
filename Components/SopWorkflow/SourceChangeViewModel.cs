using Core.Application.Messaging;
using DecoSOP.Services.Library;
using DecoSOP.Services.Online;
using Sop.Application;
using Sop.Application.Commands.DeclineSourceChange;
using Sop.Application.Commands.IncorporateSourceChange;
using Sop.Application.Queries.GetWordRevision;

namespace DecoSOP.Components.SopWorkflow;

/// <summary>
/// An Official SOP's Word file changed after go-live (Appendix A 4.12–4.13): the reviewer compares
/// the Word revision with the official page, then either incorporates the change (an edited page,
/// saved as a new official version) or declines it with a reason. Both name exactly the Word
/// revision and page version shown, so a later change is caught instead of being decided blind.
/// </summary>
public sealed class SourceChangeViewModel(
    IQueryHandler<GetWordRevisionQuery, WordRevision?> revision,
    ICommandHandler<IncorporateSourceChangeCommand, SopResult> incorporate,
    ICommandHandler<DeclineSourceChangeCommand, SopResult> decline,
    OnlineBinderService binder,
    CurrentProfile profile)
{
    private readonly string _operationId = Guid.NewGuid().ToString("N");

    public WordRevision? Revision { get; private set; }
    public string Title { get; set; } = "";
    public string Html { get; private set; } = "";
    public int PageVersion { get; private set; }
    public string Reason { get; set; } = "";
    public string? Message { get; private set; }
    public bool Done { get; private set; }
    public bool Busy { get; private set; }

    public async Task LoadAsync(int sopId)
    {
        Revision = await revision.HandleAsync(new GetWordRevisionQuery(sopId));
        if (Revision is null) return;
        var page = await binder.GetPageAsync(Revision.PageId);
        if (page is null) return;
        Title = page.Title;
        Html = page.Html;
        PageVersion = page.Version;
    }

    public bool CanDecide => Revision is { NeedsDecision: true, Observed.Readable: true } && !Done && !Busy;

    /// <summary>
    /// The Word file itself, at exactly the revision being decided on: if it was saved again since,
    /// the address says so instead of handing over the newer file. Never <c>/sops/{id}</c>, which
    /// leads to the official page the reviewer is comparing it with.
    /// </summary>
    public string? WordDownloadHref => RevisionHref is { } href ? href + "/download" : null;

    /// <summary>The exact revision being decided on, shown beside the page; null when this server cannot make PDFs.</summary>
    public string? WordPreviewSrc => WordRevisionPreview.IsSupported ? RevisionHref : null;

    private string? RevisionHref => Revision is { SourceCatalogId: int id, Observed.Hash: { } hash }
        ? $"/api/sops/{id}/word-revision/{hash}" : null;

    public Task IncorporateAsync(string editedHtml) => RunAsync(async () =>
    {
        var result = await incorporate.HandleAsync(new IncorporateSourceChangeCommand(Revision!.SopId, Revision.Observed.Hash!,
            PageVersion, Title.Trim(), OnlineHtml.Sanitize(editedHtml), await profile.SavedByAsync(), _operationId));
        return result;
    }, "The change is incorporated: the page is saved as a new official version.");

    public Task DeclineAsync() => RunAsync(async () =>
        await decline.HandleAsync(new DeclineSourceChangeCommand(Revision!.SopId, Revision.Observed.Hash!,
            PageVersion, Reason, await profile.SavedByAsync(), _operationId)),
        "The change is declined: the official page stays as it is.");

    private async Task RunAsync(Func<Task<SopResult>> action, string success)
    {
        if (!CanDecide) return;
        Busy = true;
        try
        {
            var result = await action();
            Done = result.Succeeded;
            Message = result.Succeeded ? success : result.Message;
        }
        finally { Busy = false; }
    }
}
