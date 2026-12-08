using Library.Domain;

namespace Library.Application.Commands.CreateSubfolder;

/// <summary>
/// Creates a synced folder inside the selected section's own folder. The section is the parent;
/// there is no other choice to make. Only a section with a synced folder can have one created in
/// it (the same rule as Upload).
/// </summary>
public sealed record CreateSubfolderCommand(SectionKey Parent, string Name);

/// <summary>The outcome, with a message to show. <see cref="Created"/> is the new section on success.</summary>
public sealed record CreateSubfolderResult(bool Succeeded, string Message, SectionKey? Created = null)
{
    public static CreateSubfolderResult Fail(string message) => new(false, message);
}
