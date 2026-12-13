using System.Collections.Concurrent;
using System.Security.Cryptography;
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

    private static readonly ConcurrentDictionary<string, Lazy<Task<string?>>> ActiveConversions = new();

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
        try
        {
            return await GetOrCreatePdfAsync(sourceFilePath, storedFileName, GetPreviewDirectory(), ConvertToPdfAsync);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _lastError = $"Cannot prepare PDF preview: {ex.Message}";
            return null;
        }
    }

    internal static async Task<string?> GetOrCreatePdfAsync(string sourceFilePath, string storedFileName,
        string previewDir, Func<string, string, string, Task<string?>> convert)
    {
        // Keep the read handle while hashing and taking the snapshot. A sync or Office save
        // cannot replace the bytes between those steps on Windows.
        await using var source = File.Open(sourceFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(source));
        var name = Path.GetFileName(sourceFilePath);
        var identity = System.Text.Encoding.UTF8.GetBytes(storedFileName.Replace('\\', '/') + "\0" + name);
        var folder = Path.Combine(previewDir, Convert.ToHexStringLower(SHA256.HashData(identity)));
        var cached = Path.Combine(folder, digest + ".pdf");
        if (File.Exists(cached)) return cached;

        var conversion = ActiveConversions.GetOrAdd(cached, _ => new Lazy<Task<string?>>(ConvertSnapshotAsync));
        try { return await conversion.Value; }
        finally { ActiveConversions.TryRemove(new KeyValuePair<string, Lazy<Task<string?>>>(cached, conversion)); }

        async Task<string?> ConvertSnapshotAsync()
        {
            if (File.Exists(cached)) return cached;
            Directory.CreateDirectory(folder);
            var work = Directory.CreateDirectory(Path.Combine(folder, Guid.NewGuid().ToString("N")));
            try
            {
                var snapshot = Path.Combine(work.FullName, name);
                source.Position = 0;
                await using (var copy = File.Create(snapshot))
                    await source.CopyToAsync(copy);
                source.Close();

                var output = Path.ChangeExtension(snapshot, ".pdf");
                var result = await convert(snapshot, work.FullName, output);
                if (result is null || !File.Exists(output) || new FileInfo(output).Length == 0)
                    return null;
                // The immutable PDF becomes visible only after the converter finishes.
                try { File.Move(output, cached); }
                catch (IOException) when (File.Exists(cached)) { }
                return cached;
            }
            finally { work.Delete(recursive: true); }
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

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var stdoutTask = process.StandardOutput.ReadToEndAsync(deadline.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(deadline.Token);
            // Wait up to 60 seconds for conversion
            bool completed;
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60)); completed = true; }
            catch (TimeoutException) { completed = false; }

            if (!completed)
            {
                _lastError = "LibreOffice conversion timed out after 60 seconds";
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                return null;
            }

            var stdout = await stdoutTask;
            var stderr = await stderrTask;

            if (process.ExitCode != 0)
            {
                _lastError = $"LibreOffice exited with code {process.ExitCode}. stderr: {stderr}";
                return null;
            }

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
