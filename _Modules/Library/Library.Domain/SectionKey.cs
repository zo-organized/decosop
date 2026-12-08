namespace Library.Domain;

/// <summary>A section's identity: its area plus its full path (never its folder name alone).</summary>
public sealed record SectionKey(LibraryArea Area, SectionPath Path)
{
    public override string ToString() => $"{Area}: {Path}";
}
