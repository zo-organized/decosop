namespace Sop.Application.Commands.CreateBinderSop;

/// <summary>
/// Write a new SOP directly in the Binder: creates the page, its Official SOP record (origin
/// Binder-only, "New in Binder") and official version 1, together.
/// </summary>
public sealed record CreateBinderSopCommand(int? SectionId, string Title, string Html, string? SavedBy);
