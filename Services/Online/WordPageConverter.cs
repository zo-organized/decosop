namespace DecoSOP.Services.Online;

/// <summary>
/// Converts a Word file's bytes to a Binder page in the house style: the one conversion, used by
/// the importer and by the re-import of a held-back SOP.
/// </summary>
/// <param name="allowWordAutomation">
/// Whether an old .doc may be converted by driving Microsoft Word when LibreOffice is not installed.
/// True for the command-line importer on an office PC; never in the Windows service.
/// </param>
internal sealed class WordPageConverter(bool allowWordAutomation = true) : IDisposable
{
    private readonly LegacyDocConverter _legacy = new();

    public (string Html, IReadOnlyList<string> Warnings) Convert(byte[] bytes, string extension, string title)
    {
        var isLegacy = extension.Equals(".doc", StringComparison.OrdinalIgnoreCase);
        if (isLegacy && !allowWordAutomation && PdfConversionService.GetSofficePath() is null)
            throw new InvalidOperationException("LibreOffice is not installed on the server, so an old .doc file cannot be converted");

        var snapshot = _legacy.Snapshot(bytes, extension);
        var docxPath = isLegacy ? _legacy.ToDocx(snapshot) : snapshot;

        var (docx, colorStyleMap) = WordColors.Tag(docxPath);
        Mammoth.IResult<string> converted;
        using (docx)
        {
            var converter = new Mammoth.DocumentConverter();
            if (colorStyleMap.Length > 0) converter = converter.AddStyleMap(colorStyleMap);
            converted = converter.ConvertToHtml(docx);
        }
        foreach (var temp in new[] { snapshot, docxPath }.Distinct())
            try { File.Delete(temp); } catch (IOException) { }   // the rest go with the temp folder
        var html = OnlineHtml.Sanitize(WordImporter.ApplyHouseStyle(converted.Value, title));
        if (html.Length > OnlineHtml.MaxHtmlChars)
            throw new InvalidOperationException("Converted page is larger than the binder allows");
        return (html, converted.Warnings.Select(w => w.ToString() ?? "").ToList());
    }

    public void Dispose() => _legacy.Dispose();
}
