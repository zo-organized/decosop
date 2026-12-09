namespace Sop.Application.Commands.ConfirmArchiveBatch;

/// <summary>Where one batch file went, relative to the archive folder; <see cref="PersonConfirms"/> when the server cannot read the archive.</summary>
public sealed record ArchiveMove(int ArchiveEntryId, string ArchivedRelativePath, bool PersonConfirms);

/// <summary>
/// After someone moved batch files in OneDrive by hand (§8.4, Appendix A 4.17): records each move
/// that is verified. A move is verified when the Word file is gone from the synced SOP folder and
/// the archive copy has the batch's expected fingerprint; when the archive cannot be read, only
/// if a person may confirm moves (§10 item 5), and then it is recorded as theirs. Anything else
/// stays pending with its reason. The code never moves files.
/// </summary>
public sealed record ConfirmArchiveBatchCommand(int BatchId, IReadOnlyList<ArchiveMove> Moves, string? ConfirmedBy);

public sealed record ArchiveMoveOutcome(int ArchiveEntryId, bool Verified, string? Reason);

public sealed record ConfirmArchiveResult(IReadOnlyList<ArchiveMoveOutcome> Moves, string? Message = null)
{
    public int Verified => Moves.Count(m => m.Verified);
}
