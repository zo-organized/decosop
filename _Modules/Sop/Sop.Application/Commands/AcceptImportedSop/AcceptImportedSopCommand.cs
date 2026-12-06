namespace Sop.Application.Commands.AcceptImportedSop;

/// <summary>
/// "This Binder copy is ready and official." Accepted only if the Word original still has the
/// content it was imported from; otherwise the SOP stays unofficial and goes on the exceptions list.
/// </summary>
public sealed record AcceptImportedSopCommand(int SopId, string? AcceptedBy);
