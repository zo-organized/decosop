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

    /// <summary>SHA-256 (hex) of the Word file's bytes that produced the imported page.</summary>
    public string? SourceHash { get; private set; }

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

    /// <summary>Where the Word original went, once the move is verified (set in a later release).</summary>
    public string? ArchivedPath { get; private set; }
    public DateTime? ArchivedAt { get; private set; }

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

    /// <summary>Official pages save as official; flagged working copies save for the reviewer.</summary>
    public bool CanSave => State is SopState.Official or SopState.Flagged;

    public bool CanAccept => State is SopState.Imported or SopState.Flagged;

    public bool CanFlag => State is SopState.Imported or SopState.Flagged;

    public bool CanRetire => State is not SopState.Retired;

    /// <summary>True while browsing, search and lists must open the Word original instead (§6.1).</summary>
    public bool IsWorkingCopy => State is SopState.Imported or SopState.Flagged;

    // ---------- transitions ----------

    public void Flag(DateTime at, string? by)
    {
        if (!CanFlag) throw new InvalidOperationException($"An SOP that is {State} cannot be flagged.");
        State = SopState.Flagged;
        FlaggedAt = at;
        FlaggedBy = by;
    }

    public void Accept(DateTime at, string? by)
    {
        if (!CanAccept) throw new InvalidOperationException($"An SOP that is {State} cannot be accepted.");
        State = SopState.Official;
        AcceptedAt = at;
        AcceptedBy = by;
        Exception = SourceProblem.None;
        ExceptionAt = null;
    }

    /// <summary>Acceptance was refused because the original could not be confirmed. The SOP stays unofficial.</summary>
    public void RecordSourceProblem(SourceProblem problem, DateTime at)
    {
        if (problem == SourceProblem.None) throw new ArgumentException("Use Accept to clear a problem.", nameof(problem));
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
