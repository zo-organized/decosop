using System.Data.Common;
using DecoSOP.Data;
using DecoSOP.Models;
using DecoSOP.Services.Library;
using DecoSOP.Tests.Sop;
using Library.Application.Abstractions;
using Library.Application.Queries.GetSectionContents;
using Library.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Sop.Application;
using Sop.Application.Commands.AcceptImportedSop;
using Sop.Application.Commands.ImportWordSop;
using Xunit;

namespace DecoSOP.Tests.Library;

/// <summary>
/// A small real Library on SQLite: two departments that each have a "Forms" folder, an accepted
/// SOP whose Word original is still synced, an unaccepted import, a workbook and a PDF.
/// </summary>
internal sealed class LibraryScene : IDisposable
{
    public SopBinder B { get; } = new();
    public int SurgerySection { get; private set; }
    public int SurgeryFormsSection { get; private set; }
    public int FrontDeskFormsSection { get; private set; }
    public int AcceptedPage { get; private set; }
    public int AcceptedFile { get; private set; }
    public int WaitingPage { get; private set; }
    public int WaitingFile { get; private set; }
    public int Workbook { get; private set; }
    public int FrontDeskPdf { get; private set; }

    public static readonly SectionPath Surgery = SectionPath.Of("Surgery");
    public static readonly SectionPath SurgeryForms = SectionPath.Of("Surgery", "Forms");
    public static readonly SectionPath FrontDeskForms = SectionPath.Of("Front desk", "Forms");

    public static async Task<LibraryScene> CreateAsync()
    {
        var s = new LibraryScene();
        await s.BuildAsync();
        return s;
    }

    private async Task BuildAsync()
    {
        var sterilization = SopBinder.Docx("Sterilization steps");
        await WriteAsync("Surgery/Sterilization.docx", sterilization);
        await WriteAsync("Surgery/Hand hygiene.docx", SopBinder.Docx("Wash"));
        await WriteAsync("Surgery/Forms/Consent log.xlsx", [1, 2, 3]);
        await WriteAsync("Front desk/Forms/Sign-in sheet.pdf", [4, 5, 6]);
        await B.SyncAsync();
        AcceptedFile = (await B.CatalogFileAsync("Surgery/Sterilization.docx")).Id;
        WaitingFile = (await B.CatalogFileAsync("Surgery/Hand hygiene.docx")).Id;
        Workbook = (await B.CatalogFileAsync("Surgery/Forms/Consent log.xlsx")).Id;
        FrontDeskPdf = (await B.CatalogFileAsync("Front desk/Forms/Sign-in sheet.pdf")).Id;

        // The Binder mirrors the same folders, as the importer creates them.
        SurgerySection = (await B.Binder.CreateSectionAsync(OnlineModule.Sop, "Surgery", null)).Id;
        SurgeryFormsSection = (await B.Binder.CreateSectionAsync(OnlineModule.Sop, "Forms", SurgerySection)).Id;
        var frontDesk = (await B.Binder.CreateSectionAsync(OnlineModule.Sop, "Front desk", null)).Id;
        FrontDeskFormsSection = (await B.Binder.CreateSectionAsync(OnlineModule.Sop, "Forms", frontDesk)).Id;

        var accepted = await ImportAsync("Sterilization", "Surgery/Sterilization.docx", AcceptedFile, SourceHash.Of(sterilization));
        var ok = await B.Accept.HandleAsync(new AcceptImportedSopCommand(accepted.SopId!.Value, "Pat"));
        Assert.True(ok.Succeeded, ok.Message);
        AcceptedPage = accepted.Page!.PageId;
        WaitingPage = (await ImportAsync("Hand hygiene", "Surgery/Hand hygiene.docx", WaitingFile, "unused")).Page!.PageId;
    }

    private Task<SopResult> ImportAsync(string title, string relPath, int catalogId, string hash)
        => B.Import.HandleAsync(new ImportWordSopCommand(SurgerySection, title, $"<p>{title}</p>", DateTime.UtcNow,
            relPath, catalogId, hash, 10, DateTime.UtcNow));

    public async Task WriteAsync(string relPath, byte[] bytes)
    {
        var full = Path.Combine(B.Root, relPath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, bytes);
    }

    public Task<SectionContents> ContentsAsync(SectionPath path, LibraryArea area = LibraryArea.Sops)
        => B.SectionContents.HandleAsync(new GetSectionContentsQuery(new SectionKey(area, path)));

    public void Dispose() => B.Dispose();
}

/// <summary>Counts SQL commands sent through the contexts it creates.</summary>
internal sealed class CommandCounter : DbCommandInterceptor
{
    public int Commands { get; private set; }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Commands++;
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public IDbContextFactory<AppDbContext> Catalog(string path) => new Factory<AppDbContext>(
        new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path}").AddInterceptors(this).Options, o => new AppDbContext(o));

    public IDbContextFactory<OnlineDbContext> Online(string path) => new Factory<OnlineDbContext>(
        new DbContextOptionsBuilder<OnlineDbContext>().UseSqlite($"Data Source={path}").AddInterceptors(this).Options, o => new OnlineDbContext(o));

    private sealed class Factory<T>(DbContextOptions<T> options, Func<DbContextOptions<T>, T> create) : IDbContextFactory<T>
        where T : DbContext
    {
        public T CreateDbContext() => create(options);
    }
}

/// <summary>Counts batches asked of the SOP-state port.</summary>
internal sealed class CountingStandings(ISopStandings inner) : ISopStandings
{
    public int Batches { get; private set; }

    public Task<IReadOnlyDictionary<int, PageSop>> ForPagesAsync(IReadOnlyCollection<int> pageIds, CancellationToken ct = default)
    {
        Batches++;
        return inner.ForPagesAsync(pageIds, ct);
    }

    public Task<IReadOnlyDictionary<int, SourceSop>> ForSourceFilesAsync(IReadOnlyCollection<int> fileIds, CancellationToken ct = default)
    {
        Batches++;
        return inner.ForSourceFilesAsync(fileIds, ct);
    }

    public Task<IReadOnlyList<RetiredSop>> RetiredAsync(CancellationToken ct = default)
    {
        Batches++;
        return inner.RetiredAsync(ct);
    }
}
