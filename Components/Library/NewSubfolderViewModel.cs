using Core.Application.Messaging;
using Library.Application.Commands.CreateSubfolder;
using Library.Domain;

namespace DecoSOP.Components.Library;

/// <summary>
/// "New subfolder" in the selected section's heading, beside Upload. It shows exactly where Upload
/// does (the section has a synced folder); the selected section is always the parent. It sends
/// <see cref="CreateSubfolderCommand"/>, shows the answer, and on success reloads the section's
/// contents while the selection stays where it is.
/// </summary>
public sealed class NewSubfolderViewModel(
    ICommandHandler<CreateSubfolderCommand, CreateSubfolderResult> createSubfolder, SectionContentsViewModel contents)
{
    private SectionKey? _for;
    private string? _message;

    /// <summary>The same rule as Upload: only a section with its own synced folder.</summary>
    public bool IsShown => contents.UploadHref is not null;

    public bool IsNaming => IsShown && _naming && _for == contents.Section;
    private bool _naming;

    public string Name { get; set; } = "";
    public bool IsBusy { get; private set; }
    public bool IsError { get; private set; }

    /// <summary>The last answer, while the user is still in the section it was given for.</summary>
    public string? Message => _for == contents.Section ? _message : null;

    public string ParentName => contents.Title;

    public void Start()
    {
        _for = contents.Section;
        _naming = true;
        _message = null;
        Name = "";
    }

    public void Cancel()
    {
        _naming = false;
        _message = null;
        Name = "";
    }

    public async Task CreateAsync()
    {
        if (IsBusy || contents.Section is not { } parent) return;
        IsBusy = true;
        try
        {
            _for = parent;
            var result = await createSubfolder.HandleAsync(new CreateSubfolderCommand(parent, Name));
            _message = result.Message;
            IsError = !result.Succeeded;
            if (!result.Succeeded) return;
            _naming = false;
            Name = "";
            await contents.LoadAsync(reload: true);
        }
        finally { IsBusy = false; }
    }
}
