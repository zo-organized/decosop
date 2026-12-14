namespace Sop.Application.Queries.GetChangesSinceSwitch;

/// <summary>
/// "Changes since switching to Binder" (Appendix A 4.14): SOPs edited after go-live, SOPs new in
/// the Binder, and SOPs retired after having been official. The screen and the Excel export use
/// these same rows in this same order. Read-only.
/// </summary>
public sealed record GetChangesSinceSwitchQuery(ChangeKind? Kind = null, string? SectionContains = null);

public enum ChangeKind { Edited, NewInBinder, Retired }

/// <summary>
/// One SOP. <see cref="LastChangedBy"/> is null when the history does not say who (shown as
/// "unknown", never guessed).
/// </summary>
public sealed record SopChangeRow(
    int SopId, string Title, string Section, ChangeKind Kind, int OfficialVersions, int VersionsSinceSwitch,
    DateTime? LastChangedAt, string? LastChangedBy, DateTime? RetiredAt, string? RetiredBy, string? WordOriginal, string? ArchivedPath);

public sealed record ChangesSinceSwitch(DateTime? SwitchedAt, IReadOnlyList<SopChangeRow> Rows);
