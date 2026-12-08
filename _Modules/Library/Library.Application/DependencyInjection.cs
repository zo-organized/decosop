using Core.Application.Messaging;
using Library.Application.Commands.CreateSubfolder;
using Library.Application.Commands.PreparePreview;
using Library.Application.Queries.GetFileReading;
using Library.Application.Queries.GetItemDestinations;
using Library.Application.Queries.GetRetiredItems;
using Library.Application.Queries.GetSectionContents;
using Library.Application.Queries.GetSectionTree;
using Library.Domain;

namespace Library.Application;

/// <summary>The Library module's handlers (queries and commands), for the host's container. The host supplies the ports.</summary>
public static class DependencyInjection
{
    public static IReadOnlyList<(Type Service, Type Implementation)> Handlers { get; } =
    [
        (typeof(IQueryHandler<GetSectionTreeQuery, SectionTree>), typeof(GetSectionTreeQueryHandler)),
        (typeof(IQueryHandler<GetSectionContentsQuery, SectionContents>), typeof(GetSectionContentsQueryHandler)),
        (typeof(IQueryHandler<GetItemDestinationsQuery, IReadOnlyDictionary<ItemLocator, ItemTarget>>), typeof(GetItemDestinationsQueryHandler)),
        (typeof(IQueryHandler<GetRetiredItemsQuery, IReadOnlyCollection<ItemLocator>>), typeof(GetRetiredItemsQueryHandler)),
        (typeof(IQueryHandler<GetFileReadingQuery, FileReading?>), typeof(GetFileReadingQueryHandler)),
        (typeof(ICommandHandler<CreateSubfolderCommand, CreateSubfolderResult>), typeof(CreateSubfolderCommandHandler)),
        (typeof(ICommandHandler<PreparePreviewCommand, PreviewPlan>), typeof(PreparePreviewCommandHandler)),
    ];
}
