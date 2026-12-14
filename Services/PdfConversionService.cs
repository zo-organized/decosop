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
        var name = Path.GetFileName(sourceFilePath);
        var identity = System.Text.Encoding.UTF8.GetBytes(storedFileName.Replace('\\', '/') + "\0" + name);
        var folder = Path.Combine(previewDir, Convert.ToHexStringLower(SHA256.HashData(identity)));
        var work = Directory.CreateDirectory(Path.Combine(folder, Guid.NewGuid().ToString("N")));
        try
        {
            var snapshot = Path.Combine(work.FullName, name);
            string digest;
            await using (var copy = File.Create(snapshot))
            {
                await using (var source = File.Open(sourceFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    await source.CopyToAsync(copy);
                copy.Position = 0;
                digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(copy));
            }

            var cached = Path.Combine(folder, $"{digest}.{LibreOfficeProfile.Version}.pdf");
            if (File.Exists(cached)) return cached;
            var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var active = ActiveConversions.GetOrAdd(cached, completion.Task);
            if (active != completion.Task) return await active;
            try
            {
                if (!File.Exists(cached))
                {
                    var output = Path.ChangeExtension(snapshot, ".pdf");
                    var result = await convert(snapshot, work.FullName, output);
                    if (result is null || !File.Exists(output) || new FileInfo(output).Length == 0)
                    {
                        completion.SetResult(null);
                        return null;
                    }
                    try { File.Move(output, cached); }
                    catch (IOException) when (File.Exists(cached)) { }
                }
                completion.SetResult(cached);
            }
            catch (Exception ex) { completion.SetException(ex); }
            finally { ActiveConversions.TryRemove(cached, out _); }
            return await active;
        }
        finally { work.Delete(recursive: true); }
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

            var profile = LibreOfficeProfile.Prepare(Path.Combine(DocumentService.DataDirectory, "libreoffice-profile"));
            var psi = new ProcessStartInfo
            {
                FileName = soffice,
                Arguments = $"{profile} --headless --norestore --convert-to pdf --outdir \"{previewDir}\" \"{sourceFilePath}\"",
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
