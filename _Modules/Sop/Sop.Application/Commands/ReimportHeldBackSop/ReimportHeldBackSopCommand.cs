namespace Sop.Application.Commands.ReimportHeldBackSop;

/// <summary>
/// After go-live: convert a named holdback's changed Word file again into its existing SOP and page
/// (Jennifer, 2026-12-13). The general importer stays closed; this takes an SOP, never a file, so it
/// cannot bring in anything new. <see cref="ExpectedConvertedHash"/> and <see cref="ExpectedPageVersion"/>
/// are what the screen showed, so a working copy edited meanwhile is not overwritten. A retry of a
/// finished re-import changes nothing.
/// </summary>
public sealed record ReimportHeldBackSopCommand(int SopId, string ExpectedConvertedHash, int ExpectedPageVersion, string? ReimportedBy);
