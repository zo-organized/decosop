namespace Sop.Application.Commands.RestoreSopVersion;

/// <summary>
/// Put an earlier page version back. A save like any other: for an Official SOP it produces a
/// new official version (reason Restored); the content it replaces stays in history.
/// </summary>
public sealed record RestoreSopVersionCommand(int PageId, int VersionId, string? SavedBy);
