namespace Library.Domain;

/// <summary>What a synced file is, as far as the Library's buttons care (spec §7.2).</summary>
public enum FileKind
{
    Word,
    Workbook,
    Presentation,
    Pdf,
    Image,
    Other,
}

public static class FileKinds
{
    /// <summary>Decided by the file name's extension, which is what the catalog stores.</summary>
    public static FileKind FromFileName(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".doc" or ".docx" or ".docm" or ".dot" or ".dotx" or ".rtf" or ".odt" => FileKind.Word,
        ".xls" or ".xlsx" or ".xlsm" or ".xlsb" or ".csv" or ".ods" => FileKind.Workbook,
        ".ppt" or ".pptx" or ".pptm" or ".odp" => FileKind.Presentation,
        ".pdf" => FileKind.Pdf,
        ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".tif" or ".tiff" or ".webp" => FileKind.Image,
        _ => FileKind.Other,
    };
}
