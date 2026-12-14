using DecoSOP.Components.Library;
using DecoSOP.Components.SopWorkflow;
using DecoSOP.Services.Library;
using DecoSOP.Services.Users;
using Core.Application.Messaging;
using Sop.Application.Queries.GetReviewImports;
using Sop.Domain;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// Review imports as a list with the working copy beside it: picking opens the copy without leaving the
/// screen, only waiting SOPs can be opened, and the buttons act on exactly the copy being read.
/// </summary>
public sealed class ReviewImportsPreviewTests : IDisposable
{
    private readonly SopBinder _b = new();

    public void Dispose() => _b.Dispose();

    private ReviewImportsViewModel Screen(IQueryHandler<GetReviewImportsQuery, ReviewImports>? query = null)
    {
        var identity = _b.Identity();
        return new ReviewImportsViewModel(query ?? _b.ReviewImports, _b.MarkReviewed, _b.MarkSectionReviewed, _b.Flag, _b.NotSop,
            _b.PublishHeldBack, _b.Reimport, _b.Binder, new CurrentProfile(new AppUserService(_b.CatalogDb, identity), identity));
    }

    private async Task<int> ImportedPageAsync(string title, string html) => (await _b.ImportAsync(title, html, catalogId: null)).Page!.PageId;

    [Fact]
    public async Task PickingAnSop_OpensItsWorkingCopyBesideTheList_AndTheNextOneReplacesIt()
    {
        var first = await ImportedPageAsync("Opening", "<p>Unlock the door</p>");
        var second = await ImportedPageAsync("Closing", "<p>Lock the door</p>");
        var vm = Screen();

        await vm.SelectAsync(null);
        Assert.Equal(2, vm.Imports!.Rows.Count);
        Assert.Null(vm.Open);
        Assert.Null(vm.Problem);

        await vm.SelectAsync(first);
        Assert.Contains("Unlock the door", vm.Open!.Html);

        await vm.SelectAsync(second);
        Assert.Contains("Lock the door", vm.Open!.Html);
        Assert.Equal("Closing", vm.Open.Row.Title);
        Assert.Equal("Closing", Assert.Single(vm.Imports.Rows, vm.IsSelected).Title);
    }

    [Fact]
    public async Task OnlyAnSopWaitingForReviewCanBeOpened()
    {
        await ImportedPageAsync("Opening", "<p>Unlock</p>");
        var official = await _b.OfficialAsync("Sterilization", "<p>Official</p>");
        var vm = Screen();

        foreach (var page in new[] { official.PageId, 9999 })
        {
            await vm.SelectAsync(page);
            Assert.Null(vm.Open);
            Assert.Contains("not waiting for review", vm.Problem);
        }
    }

    [Fact]
    public async Task AnActionLeavesTheSopOpen_AndShowsItsNewState()
    {
        var page = await ImportedPageAsync("Opening", "<p>Unlock</p>");
        var vm = Screen();
        await vm.SelectAsync(page);

        await vm.FlagAsync(vm.Open!.Row);

        Assert.Contains("is flagged", vm.Message);
        Assert.Equal(SopState.Flagged, vm.Open!.Row.Sop.State);
        Assert.Equal(page, vm.SelectedPageId);
    }

    [Fact]
    public async Task NotAnSop_ClosesThePreview_AndKeepsTheMessage()
    {
        var page = await ImportedPageAsync("Form", "<p>A form</p>");
        var vm = Screen();
        await vm.SelectAsync(page);

        await vm.MarkNotSopAsync(vm.Open!.Row);

        Assert.Null(vm.Open);
        Assert.Null(vm.SelectedPageId);
        Assert.Null(vm.Problem);
        Assert.Contains("marked Not an SOP", vm.Message);
    }

    [Fact]
    public async Task ACopyChangedSinceItWasOpened_IsNotActedOn_AndTheNewOneIsShown()
    {
        var page = await ImportedPageAsync("Form", "<p>Old text</p>");
        var vm = Screen();
        await vm.SelectAsync(page);
        await EditBehindAsync(page, "<p>New text</p>");

        await vm.MarkNotSopAsync(vm.Open!.Row);

        Assert.Equal(1, await _b.CountAsync("Pages", $"Id = {page} AND DeletedAt IS NULL"));
        Assert.Contains("New text", vm.Open!.Html);
        Assert.Equal((await _b.PageAsync(page)).Version, vm.Open.Row.PageVersion);
    }

    [Fact]
    public async Task ACopySavedWhileItOpens_IsShownWithTheVersionItsButtonsSend()
    {
        var page = await ImportedPageAsync("Opening", "<p>Old text</p>");
        // The list is read, then someone saves, then the page is read.
        var once = new SavesAfterFirstRead(_b.ReviewImports, () => EditBehindAsync(page, "<p>New text</p>"), times: 1);
        var vm = Screen(once);
        await vm.SelectAsync(page);
        Assert.Contains("New text", vm.Open!.Html);
        Assert.Equal((await _b.PageAsync(page)).Version, vm.Open.Row.PageVersion);

        var always = new SavesAfterFirstRead(_b.ReviewImports, () => EditBehindAsync(page, "<p>Newer</p>"), times: 9);
        vm = Screen(always);
        await vm.SelectAsync(page);
        Assert.Null(vm.Open);
        Assert.Contains("Reload to read it", vm.Problem);
    }

    [Fact]
    public async Task ASlowPick_DoesNotReplaceTheOnePickedAfterIt()
    {
        var slow = await ImportedPageAsync("Slow", "<p>Slow</p>");
        var quick = await ImportedPageAsync("Quick", "<p>Quick</p>");
        var gate = new TaskCompletionSource();
        var vm = Screen(new WaitsOnFirstRead(_b.ReviewImports, gate.Task));

        var first = vm.SelectAsync(slow);
        await vm.SelectAsync(quick);
        gate.SetResult();
        await first;

        Assert.Equal("Quick", vm.Open!.Row.Title);
    }

    [Theory]
    [InlineData("http://localhost/review-imports?page=4", true)]
    [InlineData("http://localhost/review-imports", true)]
    [InlineData("http://localhost/sops/4?in=sops/Front", false)]
    public void ReviewImportsTakesTheMiddleColumn(string uri, bool ownList) => Assert.Equal(ownList, LibraryLocation.HasOwnList(uri));

    private Task EditBehindAsync(int page, string html)
        => _b.ExecAsync($"UPDATE Pages SET Html = '{html}', Version = Version + 1 WHERE Id = {page}");

    private sealed class SavesAfterFirstRead(IQueryHandler<GetReviewImportsQuery, ReviewImports> inner, Func<Task> save, int times)
        : IQueryHandler<GetReviewImportsQuery, ReviewImports>
    {
        public async Task<ReviewImports> HandleAsync(GetReviewImportsQuery query, CancellationToken ct = default)
        {
            var result = await inner.HandleAsync(query, ct);
            if (times-- > 0) await save();
            return result;
        }
    }

    private sealed class WaitsOnFirstRead(IQueryHandler<GetReviewImportsQuery, ReviewImports> inner, Task gate)
        : IQueryHandler<GetReviewImportsQuery, ReviewImports>
    {
        private bool _first = true;

        public async Task<ReviewImports> HandleAsync(GetReviewImportsQuery query, CancellationToken ct = default)
        {
            if (_first) { _first = false; await gate; }
            return await inner.HandleAsync(query, ct);
        }
    }
}
