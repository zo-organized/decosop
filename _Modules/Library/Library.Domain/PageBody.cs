using System.Net;
using System.Text.RegularExpressions;

namespace Library.Domain;

/// <summary>
/// The start of a Binder page's stored HTML and its full length: enough to decide whether the
/// page is empty without reading every page body in a section.
/// </summary>
public sealed record PageBodySample(string Start, int Length);

/// <summary>
/// When a Binder page counts as empty: a titled page saved with nothing in it is a valid
/// placeholder, marked "Empty" in the Library and "This page has no content yet." when opened.
/// Empty means no visible text and nothing embedded: <c>&lt;p&gt;&lt;/p&gt;</c>, <c>&lt;p&gt;&amp;nbsp;&lt;/p&gt;</c>,
/// line breaks and whitespace are all empty; a picture, table or rule is content.
/// </summary>
public static partial class PageBody
{
    /// <summary>
    /// A body longer than this is never empty. An editor cleared of its text leaves a few empty
    /// paragraphs at most, so lists only need this much of each page to decide.
    /// </summary>
    public const int ScanLimit = 4000;

    public static bool IsEmpty(string? html)
    {
        if (string.IsNullOrEmpty(html)) return true;
        if (html.Length > ScanLimit) return false;
        if (Embedded().IsMatch(html)) return false;
        var text = WebUtility.HtmlDecode(Tag().Replace(Hidden().Replace(html, " "), " "));
        return text.All(c => char.IsWhiteSpace(c) || c is '​' or '‌' or '‍' or '﻿');
    }

    /// <summary>The same rule from a sample: a body longer than <see cref="ScanLimit"/> is not empty.</summary>
    public static bool IsEmpty(PageBodySample sample)
        => sample.Length <= ScanLimit && IsEmpty(sample.Start);

    [GeneratedRegex(@"<\s*(img|video|audio|iframe|embed|object|svg|canvas|table|hr|input|math)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Embedded();

    // Comments and the contents of script/style/template never show.
    [GeneratedRegex(@"<!--.*?-->|<\s*(script|style|template)\b.*?<\s*/\s*\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Hidden();

    [GeneratedRegex(@"<[^>]*>", RegexOptions.Singleline)]
    private static partial Regex Tag();
}
