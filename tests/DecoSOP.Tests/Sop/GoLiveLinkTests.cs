using System.Text.RegularExpressions;
using DecoSOP.Components.Layout;
using DecoSOP.Components.Library;
using DecoSOP.Components.Pages.Online;
using DecoSOP.Components.SopWorkflow;
using DecoSOP.Services;
using DecoSOP.Services.Library;
using DecoSOP.Services.Online;
using DecoSOP.Services.Users;
using Library.Domain;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// Go/no-go publishes for everyone, so it is not in everyone's sidebar: it is a plain link on Review
/// imports (Jennifer, 2026-12-13). The app's real screens, rendered to HTML over a real Binder.
/// </summary>
public sealed class GoLiveLinkTests : IDisposable
{
    private readonly SopBinder _b = new();

    public void Dispose() => _b.Dispose();

    [Fact]
    public async Task TheSidebar_HasTheOtherWorkflowLinks_ButNotGoNoGo()
    {
        var html = await RenderAsync<NavMenu>();

        var links = Regex.Matches(html, "class=\"nav-link[^\"]*\"[^>]*>([^<]+)</a>").Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value));
        Assert.Equal(["Home", "+ New page", "Review imports", "Exceptions", "Changes since switch", "Archive"], links);
        Assert.DoesNotContain("go-live", html);
    }

    [Fact]
    public async Task ReviewImports_AlwaysHasAPlainLinkToGoNoGo()
    {
        await AssertPlainLinkAsync("Nothing waiting for review");

        Directory.CreateDirectory(Path.Combine(_b.Root, "Dept"));
        foreach (var name in new[] { "Held", "Live" })
            await File.WriteAllBytesAsync(Path.Combine(_b.Root, "Dept", name + ".docx"), SopBinder.Docx("Wear gloves"));
        await _b.SyncAsync();
        Assert.Equal(0, await WordImporter.RunAsync(["import-online", _b.Root, "--sop-root", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]));
        await AssertPlainLinkAsync("Mark reviewed records");

        var live = (await _b.Reader.GetBySourcePathAsync("Dept/Live.docx"))!.SopId;
        Assert.True((await _b.ReviewAsync(live)).Succeeded);
        Assert.True((await _b.GoLiveAsync(live)).Succeeded);
        await AssertPlainLinkAsync("Go-live has happened");
    }

    private async Task AssertPlainLinkAsync(string state)
    {
        var html = await RenderAsync<ReviewImports>();
        Assert.Contains(state, html);
        // No class: an ordinary link, never styled as a button.
        Assert.Equal("<a href=\"/go-live\">Go/no-go</a>", Assert.Single(Regex.Matches(html, "<a [^>]*/go-live.*?</a>")).Value);
    }

    private async Task<string> RenderAsync<TScreen>() where TScreen : IComponent
    {
        var identity = _b.Identity();
        var selection = new LibrarySelection();
        var services = new ServiceCollection()
            .AddSingleton<NavigationManager, Address>()
            .AddSingleton<IJSRuntime, NoScript>()
            .AddSingleton(selection)
            .AddSingleton(new SidebarViewModel(selection))
            .AddSingleton(new SectionTreeViewModel(_b.SectionTree, selection, new NoLooks()))
            .AddSingleton(_b.Sync)
            .AddSingleton<ContextMenuState>()
            .AddSingleton(new ReviewImportsViewModel(_b.ReviewImports, _b.MarkReviewed, _b.MarkSectionReviewed, _b.Flag, _b.NotSop,
                _b.PublishHeldBack, _b.Reimport, _b.Binder, new CurrentProfile(new AppUserService(_b.CatalogDb, identity), identity)));
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<TScreen>()).ToHtmlString());
    }

    private sealed class Address : NavigationManager
    {
        public Address() => Initialize("http://localhost/", "http://localhost/review-imports");
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException(identifier);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken ct, object?[]? args) => throw new InvalidOperationException(identifier);
    }

    private sealed class NoLooks : IFolderLooks
    {
        public Task<IReadOnlyDictionary<int, FolderLook>> ForAreaAsync(LibraryArea area)
            => Task.FromResult<IReadOnlyDictionary<int, FolderLook>>(new Dictionary<int, FolderLook>());
    }
}
