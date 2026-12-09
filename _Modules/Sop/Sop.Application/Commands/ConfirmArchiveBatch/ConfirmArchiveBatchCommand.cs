namespace Sop.Application.Commands.ConfirmArchiveBatch;

/// <summary>Where one batch file went, relative to the archive folder.</summary>
public sealed record ArchiveMove(int ArchiveEntryId, string ArchivedRelativePath);

/// <summary>
/// After someone moved batch files in OneDrive by hand (§8.4, Appendix A 4.17): records each move
/// that is verified. Hash-only, with no manual override (Jennifer's §10 item 5 decision): a move is
/// verified only when the synced SOP folder can be read and the Word file is not in it, and the
/// archive copy can be read and has the SOP's reviewed (or reconciled) fingerprint. Anything else
/// stays pending with its reason and can be retried; the Binder page stays official either way.
/// The code never moves files.
/// </summary>
public sealed record ConfirmArchiveBatchCommand(int BatchId, IReadOnlyList<ArchiveMove> Moves, string? ConfirmedBy);

public sealed record ArchiveMoveOutcome(int ArchiveEntryId, bool Verified, string? Reason);

public sealed record ConfirmArchiveResult(IReadOnlyList<ArchiveMoveOutcome> Moves, string? Message = null)
{
    public int Verified => Moves.Count(m => m.Verified);
}
