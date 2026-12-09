using Core.Domain.Common;

namespace Sop.Domain;

/// <summary>
/// One archive batch (§8.4): the verified list of Word originals to be moved by hand, in OneDrive,
/// into the archive folder. The code never moves a file. A batch holds at most
/// <see cref="MaxEntries"/> files, so each move stays under rclone's deletion limit.
/// </summary>
public sealed class ArchiveBatch : BaseEntity
{
    /// <summary>The plan's cap per batch (§8.3 item 7: under rclone's --max-delete of 50).</summary>
    public const int MaxEntries = 40;

    private readonly List<ArchiveEntry> _entries = [];

    private ArchiveBatch() { }   // EF

    public int ArchiveBatchId { get; private set; }

    /// <summary>The department (top folder under the SOP root) the batch was prepared for.</summary>
    public string Department { get; private set; } = string.Empty;

    /// <summary>The Prepare request, so a retried request returns this batch rather than a second one.</summary>
    public string RequestKey { get; private set; } = string.Empty;

    public DateTime PreparedAt { get; private set; }
    public string? PreparedBy { get; private set; }

    public IReadOnlyList<ArchiveEntry> Entries => _entries;

    public override int GetId() => ArchiveBatchId;

    /// <summary>Every entry still in play is verified; superseded entries are history.</summary>
    public bool IsComplete => _entries.Any(e => e.Status != ArchiveEntryStatus.Superseded)
                              && _entries.Where(e => e.Status != ArchiveEntryStatus.Superseded).All(e => e.Status == ArchiveEntryStatus.Verified);

    /// <summary>A batch of files that passed the hash check. Refuses an empty or over-full list and duplicates.</summary>
    public static ArchiveBatch Prepare(string department, string requestKey, DateTime at, string? by,
        IReadOnlyList<(SopRecord Sop, string ExpectedHash)> files)
    {
        if (string.IsNullOrWhiteSpace(requestKey)) throw new ArgumentException("A request key is required.", nameof(requestKey));
        if (files.Count == 0) throw new InvalidOperationException("There are no Word originals ready to archive.");
        if (files.Count > MaxEntries) throw new InvalidOperationException($"A batch holds at most {MaxEntries} files.");
        if (files.Select(f => f.Sop.SopId).Distinct().Count() != files.Count)
            throw new InvalidOperationException("A Word original can only be in a batch once.");

        var batch = new ArchiveBatch { Department = department, RequestKey = requestKey, PreparedAt = at, PreparedBy = by };
        foreach (var (sop, hash) in files)
        {
            if (sop.State != SopState.Official || sop.IsArchived || sop.SourceRelativePath is null)
                throw new InvalidOperationException("Only an Official SOP's Word original that is not archived yet can be in a batch.");
            batch._entries.Add(ArchiveEntry.Pending(sop.SopId, sop.SourceRelativePath, hash));
        }
        return batch;
    }
}

/// <summary>One Word original in an archive batch, and the evidence of its move once confirmed.</summary>
public sealed class ArchiveEntry : BaseEntity
{
    private ArchiveEntry() { }   // EF

    public int ArchiveEntryId { get; private set; }
    public int ArchiveBatchId { get; private set; }
    public int SopId { get; private set; }

    /// <summary>The Word file's path under the SOP root, as it was before the move.</summary>
    public string SourceRelativePath { get; private set; } = string.Empty;

    /// <summary>The fingerprint checked when the batch was prepared (reviewed or reconciled).</summary>
    public string ExpectedHash { get; private set; } = string.Empty;

    public ArchiveEntryStatus Status { get; private set; }

    /// <summary>Where the file went, relative to the archive folder. Set only once verified.</summary>
    public string? ArchivedPath { get; private set; }
    public ArchiveVerification? Verification { get; private set; }
    public DateTime? VerifiedAt { get; private set; }
    public string? VerifiedBy { get; private set; }

    /// <summary>When and why the entry was superseded; its expected hash and path are kept as they were.</summary>
    public DateTime? SupersededAt { get; private set; }
    public string? SupersededReason { get; private set; }

    public override int GetId() => ArchiveEntryId;

    internal static ArchiveEntry Pending(int sopId, string sourceRelativePath, string expectedHash) => new()
    {
        SopId = sopId,
        SourceRelativePath = sourceRelativePath,
        ExpectedHash = expectedHash.ToLowerInvariant(),
        Status = ArchiveEntryStatus.Pending,
    };

    /// <summary>Records the verified move. Only a pending entry can be verified, and only once.</summary>
    public void Verify(string archivedPath, ArchiveVerification how, DateTime at, string? by)
    {
        if (Status == ArchiveEntryStatus.Verified) throw new InvalidOperationException("This file's move is already confirmed.");
        if (Status == ArchiveEntryStatus.Superseded) throw new InvalidOperationException("This entry was superseded by a reconciled Word change; it cannot be confirmed.");
        if (string.IsNullOrWhiteSpace(archivedPath)) throw new ArgumentException("Where the file went is required.", nameof(archivedPath));
        Status = ArchiveEntryStatus.Verified;
        ArchivedPath = archivedPath;
        Verification = how;
        VerifiedAt = at;
        VerifiedBy = by;
    }

    /// <summary>
    /// Retires a pending entry whose expected fingerprint is no longer the SOP's current one. A
    /// verified entry is never superseded; superseding twice changes nothing.
    /// </summary>
    public void Supersede(DateTime at, string reason)
    {
        if (Status == ArchiveEntryStatus.Superseded) return;
        if (Status != ArchiveEntryStatus.Pending) throw new InvalidOperationException("Only a pending entry can be superseded.");
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("A reason is required.", nameof(reason));
        Status = ArchiveEntryStatus.Superseded;
        SupersededAt = at;
        SupersededReason = reason;
    }
}
