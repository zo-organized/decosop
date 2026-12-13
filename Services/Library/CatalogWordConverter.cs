using DecoSOP.Services.Online;
using Sop.Application.Abstractions;

namespace DecoSOP.Services.Library;

/// <summary>
/// Converts the Word original a catalog ID points at, for re-importing a held-back SOP. The file is
/// read once, so the hash returned is of exactly the bytes that were converted. Writes nothing.
/// </summary>
public sealed class CatalogWordConverter(CatalogSourceFiles files, ILogger<CatalogWordConverter> log) : IWordSourceConverter
{
    public async Task<WordConversion> ConvertAsync(int catalogId, CancellationToken ct = default)
    {
        var (hash, bytes, fileName) = await files.ReadAsync(catalogId, ct);
        if (bytes is null) return new(hash, null);
        var extension = Path.GetExtension(fileName);
        if (!WordImportRules.WordExtensions.Contains(extension)) return new(hash, null);
        try
        {
            // LibreOffice (for .doc) can take a while: keep it off the circuit.
            var html = await Task.Run(() =>
            {
                using var converter = new WordPageConverter(allowWordAutomation: false);
                return converter.Convert(bytes, extension, WordImporter.TitleOf(fileName)).Html;
            }, ct);
            return new(hash, html);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A damaged or password-protected file fails in many ways inside the converter.
            log.LogWarning(ex, "Word file {CatalogId} could not be converted for re-import", catalogId);
            return new(hash, null);
        }
    }
}
