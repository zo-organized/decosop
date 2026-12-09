using System.Text;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using Sop.Application.Queries.GetArchiveBatch;
using Sop.Application.Queries.GetChangesSinceSwitch;

namespace DecoSOP.Services.Library;

/// <summary>
/// Downloads for the migration screens, written from exactly the rows the screens show, in the
/// same order. Every cell is a literal value: a title such as "=SUM(A1)" stays text in Excel
/// (string cells, never formulas), and CSV fields that a spreadsheet would read as a formula are
/// prefixed with an apostrophe.
/// </summary>
public static class SopExports
{
    public static readonly string[] ChangeColumns =
        ["Change", "SOP", "Section", "Official versions", "Versions since switch", "Last changed", "Last changed by", "Retired", "Retired by", "Word original", "Archived at"];

    public static string KindLabel(ChangeKind kind) => kind switch
    {
        ChangeKind.Edited => "Edited since switch",
        ChangeKind.NewInBinder => "New in Binder",
        _ => "Retired",
    };

    public static IReadOnlyList<string> ChangeCells(SopChangeRow r) =>
    [
        KindLabel(r.Kind), r.Title, r.Section, r.OfficialVersions.ToString(), r.VersionsSinceSwitch.ToString(),
        Local(r.LastChangedAt), r.LastChangedBy ?? "unknown", Local(r.RetiredAt), r.RetiredAt is null ? "" : r.RetiredBy ?? "unknown",
        r.WordOriginal ?? "", r.ArchivedPath ?? "",
    ];

    /// <summary>The report as an .xlsx workbook (NPOI, already referenced by the app).</summary>
    public static byte[] ChangesWorkbook(ChangesSinceSwitch report)
    {
        using var workbook = new XSSFWorkbook();
        var sheet = workbook.CreateSheet("Changes since switch");
        var bold = workbook.CreateCellStyle();
        var font = workbook.CreateFont();
        font.IsBold = true;
        bold.SetFont(font);

        var header = sheet.CreateRow(0);
        for (var c = 0; c < ChangeColumns.Length; c++)
        {
            var cell = header.CreateCell(c, CellType.String);
            cell.SetCellValue(ChangeColumns[c]);
            cell.CellStyle = bold;
        }
        for (var i = 0; i < report.Rows.Count; i++)
        {
            var row = sheet.CreateRow(i + 1);
            var cells = ChangeCells(report.Rows[i]);
            for (var c = 0; c < cells.Count; c++) row.CreateCell(c, CellType.String).SetCellValue(cells[c]);
        }
        sheet.CreateFreezePane(0, 1);
        for (var c = 0; c < ChangeColumns.Length; c++) sheet.SetColumnWidth(c, Math.Min(60, ChangeColumns[c].Length + 12) * 256);

        using var ms = new MemoryStream();
        workbook.Write(ms, leaveOpen: true);
        return ms.ToArray();
    }

    public static readonly string[] ManifestColumns =
        ["Batch", "Department", "SOP", "Word original", "Expected SHA-256", "Status", "Archived at", "Verified", "Verified on", "Verified by"];

    /// <summary>
    /// One batch's manifest as CSV (UTF-8 with BOM, so Excel opens it correctly): the list people
    /// move files from, so superseded entries are left out; they stay visible on the batch screen.
    /// </summary>
    public static byte[] ManifestCsv(ArchiveManifest m)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", ManifestColumns.Select(Field)));
        foreach (var r in m.Rows.Where(r => r.Status != Sop.Domain.ArchiveEntryStatus.Superseded))
            sb.AppendLine(string.Join(",", new[]
            {
                m.BatchId.ToString(), m.Department, r.Title, r.SourceRelativePath, r.ExpectedHash, r.Status.ToString(),
                r.ArchivedPath ?? "", r.Verification switch
                {
                    Sop.Domain.ArchiveVerification.HashMatched => "Hash matched",
                    _ => "",
                },
                Local(r.VerifiedAt), r.VerifiedBy ?? "",
            }.Select(Field)));
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    /// <summary>A CSV field: quoted when needed, and never read as a formula.</summary>
    public static string Field(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

    private static string Local(DateTime? utc) => utc is DateTime t ? t.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "";
}
