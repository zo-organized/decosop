namespace Sop.Application.Queries.GetOfficialVersions;

/// <summary>An SOP's official versions, newest first, without content.</summary>
public sealed record GetOfficialVersionsQuery(int SopId);
