using Core.Domain.Common;

namespace Sop.Domain;

/// <summary>
/// An unchangeable snapshot of SOP content that staff were directed to (spec §6.3). Never
/// edited and never pruned; the database refuses updates and deletes on its table as well.
/// </summary>
public sealed class OfficialVersion : BaseEntity
{
    private OfficialVersion() { }   // EF

    public int OfficialVersionId { get; private set; }
    public int SopId { get; private set; }

    /// <summary>1, 2, 3… per SOP.</summary>
    public int Number { get; private set; }

    /// <summary>The Binder page's version number this content had.</summary>
    public int PageVersion { get; private set; }

    public string Title { get; private set; } = string.Empty;
    public string Html { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }

    /// <summary>The profile that saved this content (D8). Not a verified person.</summary>
    public string? SavedBy { get; private set; }

    /// <summary>The profile that made it official: the acceptor, or the saver under D5.</summary>
    public string? MadeOfficialBy { get; private set; }

    public OfficialVersionReason Reason { get; private set; }

    public override int GetId() => OfficialVersionId;

    public static OfficialVersion Record(SopRecord sop, int number, int pageVersion, string title, string html,
        DateTime at, string? savedBy, string? madeOfficialBy, OfficialVersionReason reason)
    {
        if (sop.SopId == 0) throw new ArgumentException("Save the SOP record first.", nameof(sop));
        if (number < 1) throw new ArgumentOutOfRangeException(nameof(number));
        return new OfficialVersion
        {
            SopId = sop.SopId,
            Number = number,
            PageVersion = pageVersion,
            Title = title,
            Html = html,
            CreatedAt = at,
            SavedBy = savedBy,
            MadeOfficialBy = madeOfficialBy,
            Reason = reason,
        };
    }
}
