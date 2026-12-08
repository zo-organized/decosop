using Core.Application.Messaging;
using Library.Application.Abstractions;
using Library.Domain;

namespace Library.Application.Commands.CreateSubfolder;

public sealed class CreateSubfolderCommandHandler(ILibraryFolders folders)
    : ICommandHandler<CreateSubfolderCommand, CreateSubfolderResult>
{
    public async Task<CreateSubfolderResult> HandleAsync(CreateSubfolderCommand command, CancellationToken ct = default)
    {
        var parent = command.Parent;
        if (parent.Path.IsRoot)
            return CreateSubfolderResult.Fail("Choose a folder first. New top-level folders are made on the start page.");
        if (FolderNameRules.Problem(command.Name) is { } problem)
            return CreateSubfolderResult.Fail(problem);

        var name = command.Name.Trim();
        if (await folders.ParentAsync(parent, ct) is not { } folder)
            return CreateSubfolderResult.Fail($"\"{parent.Path.Name}\" has no synced folder, so a subfolder can't be made here.");
        if (FolderNameRules.IsTaken(folder.ChildNames, name))
            return CreateSubfolderResult.Fail($"\"{parent.Path.Name}\" already has a folder named \"{name}\". Choose another name.");

        await folders.CreateAsync(parent.Area, folder.FolderId, name, ct);
        return new CreateSubfolderResult(true, $"Folder \"{name}\" created in \"{parent.Path.Name}\".",
            new SectionKey(parent.Area, parent.Path.Child(name)));
    }
}
