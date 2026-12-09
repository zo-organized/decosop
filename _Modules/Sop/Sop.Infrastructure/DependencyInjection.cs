using Core.Application.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Sop.Application;
using Sop.Application.Abstractions;
using Sop.Application.Commands.CreateBinderSop;
using Sop.Application.Commands.FlagImportedSop;
using Sop.Application.Commands.ImportWordSop;
using Sop.Application.Commands.MarkNotSop;
using Sop.Application.Commands.MarkSopReviewed;
using Sop.Application.Commands.MarkSopsReviewedInSection;
using Sop.Application.Commands.PublishHeldBackSop;
using Sop.Application.Commands.PublishReviewedSops;
using Sop.Application.Commands.RecheckWordSource;
using Sop.Application.Commands.RestoreSopVersion;
using Sop.Application.Commands.RetireSop;
using Sop.Application.Commands.SaveSopPage;
using Sop.Application.Queries;
using Sop.Application.Queries.GetOfficialCopies;
using Sop.Application.Queries.GetOfficialVersion;
using Sop.Application.Queries.GetOfficialVersions;
using Sop.Application.Queries.GetReviewImports;
using Sop.Application.Queries.GetSopsForPages;
using Sop.Application.Queries.GetSopsForSources;
using Sop.Application.Queries.GetRetiredSops;
using Sop.Infrastructure.Persistence;

namespace Sop.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the Sop module: its database access and every command and query handler.
    /// The host must also register the ports this module asks for — <see cref="ISopPageStoreFactory"/>,
    /// <see cref="ISopPageDirectory"/>, <see cref="ISourceFileCatalog"/> and <see cref="ISopNotifier"/>.
    /// </summary>
    public static IServiceCollection AddSopModule(this IServiceCollection services, string binderConnectionString)
    {
        services.AddSingleton(new SopDatabaseOptions(binderConnectionString));
        services.AddDbContextFactory<SopDbContext>(o => o.UseSqlite(binderConnectionString));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ISopReader, SopReader>();
        services.AddSingleton<ISopUnitOfWork, SopUnitOfWork>();

        services.AddScoped<ICommandHandler<CreateBinderSopCommand, SopResult>, CreateBinderSopCommandHandler>();
        services.AddScoped<ICommandHandler<SaveSopPageCommand, SopResult>, SaveSopPageCommandHandler>();
        services.AddScoped<ICommandHandler<RestoreSopVersionCommand, SopResult>, RestoreSopVersionCommandHandler>();
        services.AddScoped<ICommandHandler<RetireSopCommand, SopResult>, RetireSopCommandHandler>();
        services.AddScoped<ICommandHandler<MarkSopReviewedCommand, SopResult>, MarkSopReviewedCommandHandler>();
        services.AddScoped<ICommandHandler<MarkSopsReviewedInSectionCommand, SectionReviewResult>, MarkSopsReviewedInSectionCommandHandler>();
        services.AddScoped<ICommandHandler<MarkNotSopCommand, SopResult>, MarkNotSopCommandHandler>();
        services.AddScoped<ICommandHandler<PublishReviewedSopsCommand, PublishResult>, PublishReviewedSopsCommandHandler>();
        services.AddScoped<ICommandHandler<PublishHeldBackSopCommand, SopResult>, PublishHeldBackSopCommandHandler>();
        services.AddScoped<ICommandHandler<FlagImportedSopCommand, SopResult>, FlagImportedSopCommandHandler>();
        services.AddScoped<ICommandHandler<ImportWordSopCommand, SopResult>, ImportWordSopCommandHandler>();
        services.AddScoped<ICommandHandler<RecheckWordSourceCommand, WordSourceRecheck>, RecheckWordSourceCommandHandler>();

        services.AddScoped<IQueryHandler<GetSopsForPagesQuery, IReadOnlyDictionary<int, SopInfo>>, GetSopsForPagesQueryHandler>();
        services.AddScoped<IQueryHandler<GetOfficialCopiesQuery, IReadOnlyDictionary<int, OfficialCopy>>, GetOfficialCopiesQueryHandler>();
        services.AddScoped<IQueryHandler<GetSopsForSourcesQuery, IReadOnlyDictionary<int, SopInfo>>, GetSopsForSourcesQueryHandler>();
        services.AddScoped<IQueryHandler<GetRetiredSopsQuery, IReadOnlyList<SopInfo>>, GetRetiredSopsQueryHandler>();
        services.AddScoped<IQueryHandler<GetReviewImportsQuery, ReviewImports>, GetReviewImportsQueryHandler>();
        services.AddScoped<IQueryHandler<GetOfficialVersionsQuery, IReadOnlyList<OfficialVersionInfo>>, GetOfficialVersionsQueryHandler>();
        services.AddScoped<IQueryHandler<GetOfficialVersionQuery, OfficialVersionContent?>, GetOfficialVersionQueryHandler>();
        return services;
    }

    /// <summary>A unit of work outside DI, for the command-line importer and tests.</summary>
    public static ISopUnitOfWork CreateUnitOfWork(string binderConnectionString, ISopPageStoreFactory pages)
        => new SopUnitOfWork(new SopDatabaseOptions(binderConnectionString), pages);

    /// <summary>A reader outside DI, for the command-line importer and tests.</summary>
    public static ISopReader CreateReader(string binderConnectionString)
        => new SopReader(new SopContextFactory(binderConnectionString));

    /// <summary>Creates or completes the Sop tables in the Binder database at this connection string.</summary>
    public static async Task EnsureSchemaAsync(string binderConnectionString, CancellationToken ct = default)
    {
        await using var db = new SopContextFactory(binderConnectionString).CreateDbContext();
        await SopSchema.EnsureAsync(db, ct);
    }

    private sealed class SopContextFactory(string cs) : IDbContextFactory<SopDbContext>
    {
        public SopDbContext CreateDbContext() => new(new DbContextOptionsBuilder<SopDbContext>().UseSqlite(cs).Options);
    }
}
