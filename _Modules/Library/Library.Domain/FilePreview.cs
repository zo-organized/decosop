namespace Library.Domain;

/// <summary>How the reading pane shows a synced file.</summary>
public enum PreviewKind
{
    /// <summary>The file itself, shown by the browser (PDFs and pictures).</summary>
    Original,

    /// <summary>An Office file, turned into a PDF on the server (LibreOffice) and shown as that.</summary>
    ConvertedPdf,
}

/// <summary>Why the reading pane can't show a preview. Each has its own explanation for staff.</summary>
public enum PreviewProblem
{
    /// <summary>The catalog lists the file, but it isn't on the server's disk.</summary>
    SourceMissing,

    /// <summary>An Office file, but the server has no converter (LibreOffice) to make the preview.</summary>
    ConverterMissing,

    /// <summary>The converter ran but couldn't read the file (damaged, password-protected or not what its name says).</summary>
    Unreadable,

    /// <summary>A kind of file the Library never previews (a zip, an executable…).</summary>
    NotPreviewable,
}

/// <summary>A preview to show, or the reason there is none. Exactly one of the two is set.</summary>
public sealed record PreviewPlan
{
    private PreviewPlan(PreviewKind? kind, PreviewProblem? problem) => (Kind, Problem) = (kind, problem);

    public PreviewKind? Kind { get; }
    public PreviewProblem? Problem { get; }
    public bool IsAvailable => Problem is null;

    public static PreviewPlan Show(PreviewKind kind) => new(kind, null);
    public static PreviewPlan Unavailable(PreviewProblem problem) => new(null, problem);
}

/// <summary>
/// Whether and how a synced file can be previewed (spec §7.2, read first). A preview is never
/// replaced by launching or downloading anything: when there is none, the pane says why.
/// </summary>
public static class FilePreviews
{
    /// <summary>The plan before any conversion has run, from the file's kind and what the server has.</summary>
    public static PreviewPlan Plan(FileKind kind, bool sourceExists, bool converterAvailable)
    {
        if (!sourceExists) return PreviewPlan.Unavailable(PreviewProblem.SourceMissing);
        return kind switch
        {
            FileKind.Pdf or FileKind.Image => PreviewPlan.Show(PreviewKind.Original),
            FileKind.Word or FileKind.Workbook or FileKind.Presentation => converterAvailable
                ? PreviewPlan.Show(PreviewKind.ConvertedPdf)
                : PreviewPlan.Unavailable(PreviewProblem.ConverterMissing),
            _ => PreviewPlan.Unavailable(PreviewProblem.NotPreviewable),
        };
    }

    /// <summary>After the converter has run: its PDF, or an unreadable file.</summary>
    public static PreviewPlan AfterConversion(bool produced)
        => produced ? PreviewPlan.Show(PreviewKind.ConvertedPdf) : PreviewPlan.Unavailable(PreviewProblem.Unreadable);
}
