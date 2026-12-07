namespace Sop.Application.Commands.FlagImportedSop;

/// <summary>Mark an imported SOP's conversion as needing fixes; it can then be edited in Review imports.</summary>
public sealed record FlagImportedSopCommand(int SopId, string? FlaggedBy);
