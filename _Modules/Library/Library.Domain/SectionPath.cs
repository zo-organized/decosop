namespace Library.Domain;

/// <summary>
/// Where a section sits in its area: the folder names from the area's root down, e.g.
/// <c>Surgery / Forms</c>. Sections mirror folder paths, so a Binder section and a synced folder
/// with the same path are the same section. Compared case-insensitively, as Windows folders are;
/// two folders that share a name ("Forms") under different parents are different sections.
/// </summary>
public sealed class SectionPath : IEquatable<SectionPath>
{
    private readonly string[] _segments;

    private SectionPath(string[] segments) => _segments = segments;

    /// <summary>The area's top level (no folder).</summary>
    public static SectionPath Root { get; } = new([]);

    public static SectionPath Of(IEnumerable<string> segments)
    {
        var list = new List<string>();
        foreach (var s in segments)
        {
            var name = s?.Trim() ?? "";
            if (name.Length == 0) throw new ArgumentException("A section name cannot be empty.", nameof(segments));
            list.Add(name);
        }
        return list.Count == 0 ? Root : new SectionPath([.. list]);
    }

    public static SectionPath Of(params string[] segments) => Of((IEnumerable<string>)segments);

    public IReadOnlyList<string> Segments => _segments;
    public bool IsRoot => _segments.Length == 0;
    public int Depth => _segments.Length;

    /// <summary>The last folder's name ("" for the root).</summary>
    public string Name => IsRoot ? "" : _segments[^1];

    public SectionPath? Parent => IsRoot ? null : new SectionPath(_segments[..^1]);

    public SectionPath Child(string name) => Of([.. _segments, name]);

    /// <summary>True for this section and every section below it.</summary>
    public bool Contains(SectionPath other)
        => other._segments.Length >= _segments.Length
           && _segments.Select((s, i) => Same(s, other._segments[i])).All(x => x);

    public bool Equals(SectionPath? other)
        => other is not null && other._segments.Length == _segments.Length && Contains(other);

    public override bool Equals(object? obj) => Equals(obj as SectionPath);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var s in _segments) hash.Add(s, StringComparer.OrdinalIgnoreCase);
        return hash.ToHashCode();
    }

    public static bool operator ==(SectionPath? a, SectionPath? b) => a?.Equals(b) ?? b is null;
    public static bool operator !=(SectionPath? a, SectionPath? b) => !(a == b);

    /// <summary>Orders sections as the tree shows them: a parent before its children, then by name.</summary>
    public static IComparer<SectionPath> TreeOrder { get; } = Comparer<SectionPath>.Create((a, b) =>
    {
        for (var i = 0; i < Math.Min(a._segments.Length, b._segments.Length); i++)
        {
            var c = StringComparer.OrdinalIgnoreCase.Compare(a._segments[i], b._segments[i]);
            if (c != 0) return c;
        }
        return a._segments.Length.CompareTo(b._segments.Length);
    });

    public override string ToString() => string.Join(" / ", _segments);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
