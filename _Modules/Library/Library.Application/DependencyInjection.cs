using Core.Application.Messaging;
using Library.Application.Commands.CreateSubfolder;
using Library.Application.Queries.GetItemDestinations;
using Library.Application.Queries.GetRetiredItems;
using Library.Application.Queries.GetSectionContents;
using Library.Application.Queries.GetSectionTree;
using Library.Domain;

namespace Library.Application;

/// <summary>The Library module's handlers (queries, and the one command), for the host's container. The host supplies the ports.</summary>
public static class DependencyInjection
{
    public static IReadOnlyList<(Type Service, Type Implementation)> Handlers { get; } =
    [
        (typeof(IQueryHandler<GetSectionTreeQuery, SectionTree>), typeof(GetSectionTreeQueryHandler)),
        (typeof(IQueryHandler<GetSectionContentsQuery, SectionContents>), typeof(GetSectionContentsQueryHandler)),
        (typeof(IQueryHandler<GetItemDestinationsQuery, IReadOnlyDictionary<ItemLocator, ItemTarget>>), typeof(GetItemDestinationsQueryHandler)),
        (typeof(IQueryHandler<GetRetiredItemsQuery, IReadOnlyCollection<ItemLocator>>), typeof(GetRetiredItemsQueryHandler)),
        (typeof(ICommandHandler<CreateSubfolderCommand, CreateSubfolderResult>), typeof(CreateSubfolderCommandHandler)),
    ];
}
