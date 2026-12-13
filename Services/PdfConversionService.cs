using System.Collections.Concurrent;
using System.Diagnostics;

namespace DecoSOP.Services;

/// <summary>
/// Converts Office documents (DOC, DOCX, XLSX, XLS) to PDF using LibreOffice.
/// Caches converted PDFs in a previews directory so conversion only happens once.
/// </summary>
public static class PdfConversionService
{
    private static readonly HashSet<string> ConvertibleExtensions =
        [".doc", ".docx", ".xlsx", ".xls", ".ppt", ".pptx", ".odt", ".ods", ".odp", ".rtf"];

    // Track in-progress conversions to avoid duplicate work
    private static readonly ConcurrentDictionary<string, Task<string?>> ActiveConversions = new();

    // One LibreOffice at a time: two on the same user profile make the second fail. A profile of its
    // own for each run would avoid that too, but doubles the time every preview takes.
    private static readonly SemaphoreSlim OneConversion = new(1, 1);

    private static string? _sofficePath;
    private static string? _lastError;

    public static string? LastError => _lastError;

    public static bool CanConvert(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ConvertibleExtensions.Contains(ext) && IsLibreOfficeAvailable();
    }

    /// <summary>
    /// Get or create a PDF preview for the given source file.
    /// Returns the path to the cached PDF, or null if conversion fails.
    /// </summary>
    public static async Task<string?> GetOrCreatePdfAsync(string sourceFilePath, string storedFileName)
    {
        var previewDir = GetPreviewDirectory();
        // Flatten subdirectory separators so all previews go in a single flat directory
        var flatName = storedFileName.Replace('/', '_').Replace('\\', '_');
        var pdfFileName = Path.ChangeExtension(flatName, ".pdf");
        var pdfPath = Path.Combine(previewDir, pdfFileName);

        // Return cached PDF if it exists and is newer than the source
        if (File.Exists(pdfPath))
        {
            var sourceTime = File.GetLastWriteTimeUtc(sourceFilePath);
            var pdfTime = File.GetLastWriteTimeUtc(pdfPath);
            if (pdfTime >= sourceTime)
                return pdfPath;
        }

        // Use ConcurrentDictionary to ensure only one conversion per file at a time
        var task = ActiveConversions.GetOrAdd(pdfPath, _ => ConvertToPdfAsync(sourceFilePath, previewDir, pdfPath));

        try
        {
            return await task;
        }
        finally
        {
            ActiveConversions.TryRemove(pdfPath, out _);
        }
    }

    private static async Task<string?> ConvertToPdfAsync(string sourceFilePath, string previewDir, string expectedPdfPath)
    {
        await OneConversion.WaitAsync();
        try { return await RunConversionAsync(sourceFilePath, previewDir, expectedPdfPath); }
        finally { OneConversion.Release(); }
    }

    private static async Task<string?> RunConversionAsync(string sourceFilePath, string previewDir, string expectedPdfPath)
    {
        var soffice = FindSoffice();
        if (soffice is null)
        {
            _lastError = "LibreOffice not found on this system";
            return null;
        }

        try
        {
            if (!File.Exists(sourceFilePath))
            {
                _lastError = $"Source file not found: {sourceFilePath}";
                return null;
            }

            var psi = new ProcessStartInfo
            {
                FileName = soffice,
                Arguments = $"--headless --norestore --convert-to pdf --outdir \"{previewDir}\" \"{sourceFilePath}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process is null)
            {
                _lastError = "Failed to start LibreOffice process";
                return null;
            }

            var stdout = await process.StandardOutput.ReadToEndAsync();
            var stderr = await process.StandardError.ReadToEndAsync();

            // Wait up to 60 seconds for conversion
            bool completed;
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60)); completed = true; }
            catch (TimeoutException) { completed = false; }

            if (!completed)
            {
                _lastError = "LibreOffice conversion timed out after 60 seconds";
                try { process.Kill(); } catch { }
                return null;
            }

            if (process.ExitCode != 0)
            {
                _lastError = $"LibreOffice exited with code {process.ExitCode}. stderr: {stderr}";
                return null;
            }

            // LibreOffice names the output based on the source filename's basename
            var sourceNameWithoutExt = Path.GetFileNameWithoutExtension(sourceFilePath);
            var generatedPdfPath = Path.Combine(previewDir, sourceNameWithoutExt + ".pdf");

            if (File.Exists(generatedPdfPath))
            {
                // If the generated name differs from expected, rename it
                if (generatedPdfPath != expectedPdfPath && !File.Exists(expectedPdfPath))
                    File.Move(generatedPdfPath, expectedPdfPath);

                return File.Exists(expectedPdfPath) ? expectedPdfPath : generatedPdfPath;
            }

            // Check if the expected path exists (in case names matched)
            if (File.Exists(expectedPdfPath))
                return expectedPdfPath;

            _lastError = $"LibreOffice completed but PDF not found. stdout: {stdout}. Expected: {expectedPdfPath}";
            return null;
        }
        catch (Exception ex)
        {
            _lastError = $"Exception during conversion: {ex.Message}";
            return null;
        }
    }

    private static string? FindSoffice()
    {
        if (_sofficePath is not null)
            return File.Exists(_sofficePath) ? _sofficePath : null;

        // Check common Windows install locations
        var candidates = new[]
        {
            @"C:\Program Files\LibreOffice\program\soffice.exe",
            @"C:\Program Files (x86)\LibreOffice\program\soffice.exe",
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path))
            {
                _sofficePath = path;
                return path;
            }
        }

        // Try PATH
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "soffice.exe");
            if (File.Exists(candidate))
            {
                _sofficePath = candidate;
                return candidate;
            }
        }

        return null;
    }

    public static bool IsLibreOfficeAvailable() => FindSoffice() is not null;

    /// <summary>Resolved path to soffice.exe, or null if LibreOffice isn't installed.</summary>
    internal static string? GetSofficePath() => FindSoffice();

    private static string GetPreviewDirectory()
    {
        var dir = Path.Combine(DocumentService.DataDirectory, "doc-uploads", "previews");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
