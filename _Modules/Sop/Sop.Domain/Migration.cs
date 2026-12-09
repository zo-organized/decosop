using Core.Domain.Common;

namespace Sop.Domain;

/// <summary>
/// The migration's go-live marker (D16): absent while the migration is open; written once, by the
/// go-live Publish, when it closes. After it, section review and the go-live Publish are no longer
/// offered, SOP-area imports are refused, and only named holdbacks can still be published.
/// </summary>
public sealed class MigrationClosure : BaseEntity
{
    private MigrationClosure() { }   // EF

    /// <summary>Always 1: there is one migration.</summary>
    public int MigrationClosureId { get; private set; }

    public DateTime ClosedAt { get; private set; }
    public string? ClosedBy { get; private set; }

    /// <summary>The Publish request that closed it, so a retried request gets the same answer.</summary>
    public string OperationId { get; private set; } = string.Empty;

    public override int GetId() => MigrationClosureId;

    public static MigrationClosure Close(DateTime at, string? by, string operationId)
    {
        if (string.IsNullOrWhiteSpace(operationId)) throw new ArgumentException("An operation ID is required.", nameof(operationId));
        return new MigrationClosure { MigrationClosureId = 1, ClosedAt = at, ClosedBy = by, OperationId = operationId };
    }
}

/// <summary>One SOP's go-live outcome: published by the go-live Publish, or a named holdback (§6.1).</summary>
public sealed class MigrationMember : BaseEntity
{
    private MigrationMember() { }   // EF

    public int SopId { get; private set; }
    public MigrationOutcome Outcome { get; private set; }
    public DateTime RecordedAt { get; private set; }

    /// <summary>When a held-back SOP was later published on its own.</summary>
    public DateTime? PublishedAt { get; private set; }

    public override int GetId() => SopId;

    public static MigrationMember Published(int sopId, DateTime at)
        => new() { SopId = sopId, Outcome = MigrationOutcome.Published, RecordedAt = at, PublishedAt = at };

    public static MigrationMember HeldBack(int sopId, DateTime at)
        => new() { SopId = sopId, Outcome = MigrationOutcome.HeldBack, RecordedAt = at };

    /// <summary>True for an SOP whose Word original belongs on the migration list once it still matches its fingerprint (D18).</summary>
    public bool WasPublished => Outcome is MigrationOutcome.Published or MigrationOutcome.HeldBackPublished;

    public void HeldBackSopPublished(DateTime at)
    {
        if (Outcome != MigrationOutcome.HeldBack) throw new InvalidOperationException("Only a named holdback is published on its own.");
        Outcome = MigrationOutcome.HeldBackPublished;
        PublishedAt = at;
    }
}

/// <summary>
/// The evidence that an Official SOP's changed Word file was incorporated or declined (§6.6): the
/// exact Word hash looked at, who, when and why. Kept permanently, like official versions.
/// </summary>
public sealed class SourceResolution : BaseEntity
{
    private SourceResolution() { }   // EF

    public int SourceResolutionId { get; private set; }
    public int SopId { get; private set; }
    public SourceResolutionKind Kind { get; private set; }
    public string WordHash { get; private set; } = string.Empty;

    /// <summary>The page version the reviewer compared against (Declined) or saved (Incorporated).</summary>
    public int PageVersion { get; private set; }

    /// <summary>The official version the incorporation produced; null when declined.</summary>
    public int? OfficialVersionId { get; private set; }

    public string? Reason { get; private set; }
    public DateTime At { get; private set; }
    public string? By { get; private set; }

    /// <summary>The request, so a retry records one decision.</summary>
    public string OperationId { get; private set; } = string.Empty;

    public override int GetId() => SourceResolutionId;

    public static SourceResolution Incorporated(SopRecord sop, string wordHash, int pageVersion, int officialVersionId,
        DateTime at, string? by, string operationId)
        => Create(sop, SourceResolutionKind.Incorporated, wordHash, pageVersion, officialVersionId, null, at, by, operationId);

    public static SourceResolution Declined(SopRecord sop, string wordHash, int pageVersion, string reason,
        DateTime at, string? by, string operationId)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("Say why the Word change is declined.", nameof(reason));
        return Create(sop, SourceResolutionKind.Declined, wordHash, pageVersion, null, reason.Trim(), at, by, operationId);
    }

    private static SourceResolution Create(SopRecord sop, SourceResolutionKind kind, string wordHash, int pageVersion,
        int? officialVersionId, string? reason, DateTime at, string? by, string operationId)
    {
        if (sop.SopId == 0) throw new ArgumentException("Save the SOP record first.", nameof(sop));
        if (string.IsNullOrWhiteSpace(wordHash)) throw new ArgumentException("The Word hash looked at is required.", nameof(wordHash));
        if (string.IsNullOrWhiteSpace(operationId)) throw new ArgumentException("An operation ID is required.", nameof(operationId));
        return new SourceResolution
        {
            SopId = sop.SopId, Kind = kind, WordHash = wordHash.ToLowerInvariant(), PageVersion = pageVersion,
            OfficialVersionId = officialVersionId, Reason = reason, At = at, By = by, OperationId = operationId,
        };
    }
}
