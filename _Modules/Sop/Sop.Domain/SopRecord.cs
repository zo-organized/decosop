using Core.Domain.Common;

namespace Sop.Domain;

/// <summary>
/// The Sop module's record that a procedure exists, where it came from, and which copy is
/// official (spec §6.1). It refers to the Binder page and the catalog file by ID only.
/// State changes go through the methods here, which say what is allowed; handlers check the
/// <c>Can…</c> properties first and turn a "no" into a refused result.
/// </summary>
public sealed class SopRecord : BaseEntity
{
    private SopRecord() { }   // EF

    public int SopId { get; private set; }

    /// <summary>The Binder page (Pages module ID).</summary>
    public int PageId { get; private set; }

    public SopOrigin Origin { get; private set; }
    public SopState State { get; private set; }

    /// <summary>The Word file's path under the SOP root at import ("/" separators). Kept after archiving.</summary>
    public string? SourceRelativePath { get; private set; }

    /// <summary>The Word file's catalog ID at import. Authoritative for redirects (§6.2).</summary>
    public int? SourceCatalogId { get; private set; }

    /// <summary>SHA-256 (hex) of the Word file's bytes at the first import. Provenance only; never changed.</summary>
    public string? SourceHash { get; private set; }

    /// <summary>
    /// SHA-256 of the Word bytes the current working copy was converted from. Equals
    /// <see cref="SourceHash"/> until a changed source is converted again before go-live (§6.7).
    /// </summary>
    public string? ConvertedHash { get; private set; }

    /// <summary>The Word fingerprint the reviewer checked (D17). Used at publish and before archiving.</summary>
    public string? ReviewedHash { get; private set; }

    /// <summary>The exact Binder page version the reviewer checked. Publish makes this content official.</summary>
    public int? ReviewedPageVersion { get; private set; }
    public DateTime? ReviewedAt { get; private set; }
    public string? ReviewedBy { get; private set; }

    /// <summary>
    /// After go-live: the Word fingerprint a reviewer last reconciled with the page (Incorporate or
    /// Decline, §6.6). When set, it replaces <see cref="ReviewedHash"/> for the archive check.
    /// </summary>
    public string? ReconciledHash { get; private set; }

    /// <summary>Why the SOP was last flagged by the system ("The Word original changed; converted again").</summary>
    public string? FlagReason { get; private set; }

    public DateTime? NotSopAt { get; private set; }
    public string? NotSopBy { get; private set; }

    /// <summary>For display only; the hash is what decides.</summary>
    public long? SourceSize { get; private set; }
    public DateTime? SourceModifiedAt { get; private set; }

    public DateTime? ImportedAt { get; private set; }
    public DateTime? AcceptedAt { get; private set; }
    public string? AcceptedBy { get; private set; }
    public DateTime? FlaggedAt { get; private set; }
    public string? FlaggedBy { get; private set; }
    public DateTime? RetiredAt { get; private set; }
    public string? RetiredBy { get; private set; }

    /// <summary>Where the Word original went, once the move is verified (§8.4).</summary>
    public string? ArchivedPath { get; private set; }
    public DateTime? ArchivedAt { get; private set; }

    /// <summary>The archive batch the original moved in, once verified.</summary>
    public int? ArchiveBatch { get; private set; }

    /// <summary>The current official version, once there is one.</summary>
    public int? OfficialVersionId { get; private set; }

    /// <summary>Why the last acceptance was refused, shown on the exceptions list. None when clear.</summary>
    public SourceProblem Exception { get; private set; }
    public DateTime? ExceptionAt { get; private set; }

    public override int GetId() => SopId;

    // ---------- creation ----------

    public static SopRecord ImportFromWord(int pageId, string sourceRelativePath, int? sourceCatalogId,
        string sourceHash, long sourceSize, DateTime sourceModifiedAt, DateTime importedAt)
    {
        if (string.IsNullOrWhiteSpace(sourceRelativePath)) throw new ArgumentException("A source path is required.", nameof(sourceRelativePath));
        if (string.IsNullOrWhiteSpace(sourceHash)) throw new ArgumentException("A source hash is required.", nameof(sourceHash));
        return new SopRecord
        {
            PageId = pageId,
            Origin = SopOrigin.WordImport,
            State = SopState.Imported,
            SourceRelativePath = sourceRelativePath,
            SourceCatalogId = sourceCatalogId,
            SourceHash = sourceHash.ToLowerInvariant(),
            ConvertedHash = sourceHash.ToLowerInvariant(),
            SourceSize = sourceSize,
            SourceModifiedAt = sourceModifiedAt,
            ImportedAt = importedAt,
            // Known up front: without a catalog ID readers can never be sent to the page.
            Exception = sourceCatalogId is null ? SourceProblem.NotInCatalog : SourceProblem.None,
            ExceptionAt = sourceCatalogId is null ? importedAt : null,
        };
    }

    /// <summary>A page written directly in the Binder: official from its first save (§6.1).</summary>
    public static SopRecord CreateBinderOnly(int pageId, DateTime at, string? by) => new()
    {
        PageId = pageId,
        Origin = SopOrigin.BinderOnly,
        State = SopState.Official,
        AcceptedAt = at,
        AcceptedBy = by,
    };

    /// <summary>A pre-pilot page being retired: recorded so the retirement is on file.</summary>
    public static SopRecord RetirePrePilot(int pageId, DateTime at, string? by) => new()
    {
        PageId = pageId,
        Origin = SopOrigin.PrePilot,
        State = SopState.Retired,
        RetiredAt = at,
        RetiredBy = by,
    };

    // ---------- rules ----------

    /// <summary>
    /// Official pages save as official; flagged and reviewed working copies save for the reviewer
    /// (a save to a Reviewed copy returns it to Flagged, §6.1).
    /// </summary>
    public bool CanSave => State is SopState.Official or SopState.Flagged or SopState.Reviewed;

    public bool CanFlag => IsWorkingCopy;

    public bool CanRetire => State is not (SopState.Retired or SopState.NotSop);

    /// <summary>
    /// True while the SOP is not yet published: browsing, search and lists open the Word original
    /// instead, and the working copy opens only in Review imports (§6.1).
    /// </summary>
    public bool IsWorkingCopy => State is SopState.Imported or SopState.Flagged or SopState.Reviewed;

    /// <summary>Imported or Flagged, or Reviewed again; a Not-an-SOP form, Official or Retired SOP can't be.</summary>
    public bool CanMarkReviewed => IsWorkingCopy;

    /// <summary>The bytes the working copy came from: <see cref="ConvertedHash"/>, or the import hash on records made before it existed.</summary>
    public string? CurrentConvertedHash => ConvertedHash ?? SourceHash;

    /// <summary>
    /// True when the review still holds (D17): Reviewed, the Word file still has the reviewed
    /// fingerprint and the page is still at the reviewed version.
    /// </summary>
    public bool ReviewHolds(string? wordHash, int pageVersion)
        => State == SopState.Reviewed && ReviewedPageVersion == pageVersion && SameHash(wordHash, ReviewedHash);

    /// <summary>The fingerprint an archive batch checks the Word file against (§6.6).</summary>
    public string? ArchiveCheckHash => ReconciledHash ?? ReviewedHash;

    public bool IsArchived => ArchivedAt is not null;

    public static bool SameHash(string? a, string? b)
        => a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ---------- transitions ----------

    /// <summary>Flags the working copy for fixing. A review it had no longer holds.</summary>
    public void Flag(DateTime at, string? by, string? reason = null)
    {
        if (!CanFlag) throw new InvalidOperationException($"An SOP that is {State} cannot be flagged.");
        ClearReview();
        State = SopState.Flagged;
        FlaggedAt = at;
        FlaggedBy = by;
        FlagReason = reason;
    }

    /// <summary>
    /// Records the review (D17): the Word fingerprint and the exact page version checked. The
    /// fingerprint must be the one the working copy was converted from. Nothing staff see changes.
    /// </summary>
    public void MarkReviewed(string wordHash, int pageVersion, DateTime at, string? by)
    {
        if (!CanMarkReviewed) throw new InvalidOperationException($"An SOP that is {State} cannot be marked reviewed.");
        if (!SameHash(wordHash, CurrentConvertedHash))
            throw new InvalidOperationException("The Word file is not the one this working copy was converted from.");
        State = SopState.Reviewed;
        ReviewedHash = wordHash.ToLowerInvariant();
        ReviewedPageVersion = pageVersion;
        ReviewedAt = at;
        ReviewedBy = by;
        FlagReason = null;
        Exception = SourceProblem.None;
        ExceptionAt = null;
    }

    /// <summary>The reviewer saved the working copy: a Reviewed SOP goes back to Flagged (§6.1).</summary>
    public void WorkingCopyEdited(DateTime at, string? by)
    {
        if (State == SopState.Reviewed) Flag(at, by, "The working copy was edited after its review.");
    }

    /// <summary>
    /// A changed Word source was converted again into the same page before the SOP was published
    /// (by the importer before go-live, §6.7, or as a named holdback's re-import after it): the
    /// new fingerprint is recorded, any review is cleared, and the SOP needs another review.
    /// <see cref="SourceHash"/> is kept.
    /// </summary>
    public void Reconverted(string newConvertedHash, DateTime at, string? by)
    {
        if (!IsWorkingCopy) throw new InvalidOperationException($"An SOP that is {State} is never converted again.");
        ConvertedHash = newConvertedHash.ToLowerInvariant();
        Flag(at, by, ReconvertedReason);
        Exception = SourceProblem.None;
        ExceptionAt = null;
    }

    public const string ReconvertedReason = "The Word original changed; converted again.";

    /// <summary>Publish (§6.1): the reviewed SOP becomes Official. The caller records official version 1 from the reviewed page version.</summary>
    public void Publish(DateTime at, string? by)
    {
        if (State != SopState.Reviewed) throw new InvalidOperationException($"An SOP that is {State} cannot be published.");
        State = SopState.Official;
        AcceptedAt = at;
        AcceptedBy = by;
        Exception = SourceProblem.None;
        ExceptionAt = null;
    }

    /// <summary>The Word file is a form (§6.7). The caller hides the working copy in the same transaction.</summary>
    public void MarkNotSop(DateTime at, string? by)
    {
        if (!IsWorkingCopy) throw new InvalidOperationException($"An SOP that is {State} cannot be marked Not an SOP.");
        ClearReview();
        State = SopState.NotSop;
        NotSopAt = at;
        NotSopBy = by;
        Exception = SourceProblem.None;
        ExceptionAt = null;
    }

    /// <summary>An Official SOP's changed Word file was incorporated or declined (§6.6): this fingerprint is now the one archived against.</summary>
    public void Reconciled(string wordHash, DateTime at)
    {
        if (State != SopState.Official) throw new InvalidOperationException("Only an Official SOP's Word changes are incorporated or declined.");
        ReconciledHash = wordHash.ToLowerInvariant();
        Exception = SourceProblem.None;
        ExceptionAt = null;
    }

    /// <summary>The Word original's move to the archive was verified (§8.4).</summary>
    public void Archived(string archivedPath, DateTime at, int batchId)
    {
        if (State != SopState.Official) throw new InvalidOperationException("Only an Official SOP's Word original is archived.");
        if (IsArchived) throw new InvalidOperationException("This SOP's Word original is already archived.");
        if (string.IsNullOrWhiteSpace(archivedPath)) throw new ArgumentException("An archive path is required.", nameof(archivedPath));
        ArchivedPath = archivedPath;
        ArchivedAt = at;
        ArchiveBatch = batchId;
    }

    private void ClearReview()
    {
        ReviewedHash = null;
        ReviewedPageVersion = null;
        ReviewedAt = null;
        ReviewedBy = null;
    }

    /// <summary>The original could not be confirmed (at review, publish or archive). Puts the SOP on the exceptions list.</summary>
    public void RecordSourceProblem(SourceProblem problem, DateTime at)
    {
        if (problem == SourceProblem.None) throw new ArgumentException("A problem is required.", nameof(problem));
        Exception = problem;
        ExceptionAt = at;
    }

    public void Retire(DateTime at, string? by)
    {
        if (!CanRetire) throw new InvalidOperationException("This SOP is already retired.");
        State = SopState.Retired;
        RetiredAt = at;
        RetiredBy = by;
    }

    public void PointToOfficialVersion(OfficialVersion version)
    {
        if (version.SopId != SopId) throw new ArgumentException("That version belongs to another SOP.", nameof(version));
        if (version.OfficialVersionId == 0) throw new ArgumentException("Save the version first.", nameof(version));
        OfficialVersionId = version.OfficialVersionId;
    }
}
