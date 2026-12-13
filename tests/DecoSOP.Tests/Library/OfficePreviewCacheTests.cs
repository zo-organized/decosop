using DecoSOP.Services;
using Xunit;

namespace DecoSOP.Tests.Library;

public sealed class OfficePreviewCacheTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private int conversions;

    private string Write(string relative, string contents)
    {
        var path = Path.Combine(root.FullName, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
        return path;
    }

    private Task<string?> Preview(string relative) =>
        PdfConversionService.GetOrCreatePdfAsync(Path.Combine(root.FullName, relative), relative,
            Path.Combine(root.FullName, "cache"), async (source, directory, _) =>
            {
                conversions++;
                // Match LibreOffice: it names the output after the input's basename.
                var pdf = Path.Combine(directory, Path.GetFileNameWithoutExtension(source) + ".pdf");
                await File.WriteAllBytesAsync(pdf, await File.ReadAllBytesAsync(source));
                return pdf;
            });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EditedSubfolderFileServesCurrentBytes(bool backdate)
    {
        const string name = "Surgery/Live.docx";
        Write(name, "first");
        var first = await Preview(name);
        Assert.Equal("first", File.ReadAllText(first!));
        var path = Write(name, "other");
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(first!).AddHours(backdate ? -1 : 1));

        var second = await Preview(name);
        Assert.Equal("other", File.ReadAllText(second!));
        Assert.Equal(second, await Preview(name));
        Assert.Equal(2, conversions);
        Assert.Empty(Directory.GetFiles(Path.Combine(root.FullName, "cache"), "Live.pdf", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task SameNamedFilesAndFlattenedPathAliasesRemainIndependent()
    {
        string[] names = ["Surgery/Live.docx", "Forms/Live.docx", "Surgery_Live.docx"];
        foreach (var name in names) Write(name, name);
        var previews = await Task.WhenAll(names.Select(Preview));
        for (int i = 0; i < names.Length; i++)
            Assert.Equal(names[i], File.ReadAllText(previews[i]!));
    }

    [Fact]
    public async Task FailedConversionAfterEditDoesNotServePreviousVersion()
    {
        const string name = "Surgery/Live.docx";
        Write(name, "first");
        Assert.NotNull(await Preview(name));
        var path = Write(name, "second");
        var result = await PdfConversionService.GetOrCreatePdfAsync(path, name,
            Path.Combine(root.FullName, "cache"), (_, _, _) => Task.FromResult<string?>(null));
        Assert.Null(result);
        Assert.Equal("second", File.ReadAllText((await Preview(name))!));
    }

    [Fact]
    public async Task WriterCanKeepOriginalOpenAcrossCacheMissAndHit()
    {
        const string name = "Surgery/Live.docx";
        var path = Write(name, "first");
        using var writer = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        var first = await Preview(name);
        Assert.Equal("first", File.ReadAllText(first!));
        Assert.Equal(first, await Preview(name));
        Assert.Equal(1, conversions);

        writer.Write("other"u8);
        writer.Flush();
        var second = await Preview(name);
        Assert.Equal("other", File.ReadAllText(second!));
        Assert.Equal(2, conversions);
    }

    public void Dispose() => root.Delete(recursive: true);
}
