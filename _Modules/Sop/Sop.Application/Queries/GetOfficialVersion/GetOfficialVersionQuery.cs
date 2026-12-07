namespace Sop.Application.Queries.GetOfficialVersion;

/// <summary>One official version with its content, exactly as it was recorded.</summary>
public sealed record GetOfficialVersionQuery(int OfficialVersionId);

public sealed record OfficialVersionContent(OfficialVersionInfo Info, string Html);
