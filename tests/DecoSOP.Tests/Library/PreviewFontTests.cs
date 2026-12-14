using System.IO.Compression;
using System.Security.Cryptography;
using DecoSOP.Services;
using UglyToad.PdfPig;
using Xunit;

namespace DecoSOP.Tests.Library;

/// <summary>Runs only where LibreOffice is installed, because it makes a real PDF.</summary>
public sealed class LibreOfficeFactAttribute : FactAttribute
{
    public LibreOfficeFactAttribute()
    {
        if (!PdfConversionService.IsLibreOfficeAvailable()) Skip = "LibreOffice is not installed here.";
    }
}

/// <summary>
/// Word saves Aptos as the default fonts, which Windows and LibreOffice do not have. Previews must use
/// a clean sans font for it, and PDFs cached before that rule existed must not be served.
/// </summary>
public sealed class PreviewFontTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("decosop-fonts-");

    [LibreOfficeFact]
    public async Task AWordFileWithAptosDefaultsIsShownInCarlito()
    {
        // A new name each run, so the PDF is really made and not found in the cache.
        var name = $"Aptos {Guid.NewGuid():N}.docx";
        var source = Path.Combine(root.FullName, name);
        WriteAptosWordFile(source);

        var pdf = await PdfConversionService.GetOrCreatePdfAsync(source, name);

        Assert.True(pdf is not null, PdfConversionService.LastError);
        try
        {
            using var document = PdfDocument.Open(pdf);
            var letters = document.GetPages().SelectMany(p => p.Letters).Where(l => !string.IsNullOrWhiteSpace(l.Value)).ToList();
            var fonts = letters.Select(l => l.FontName!.Split('+')[^1]).Distinct().Order().ToArray();
            Assert.Equal("HeadingBodyBoldNarrow", string.Concat(letters.Select(l => l.Value)));
            Assert.Equal(["Carlito", "Carlito-Bold"], fonts);
        }
        finally { Directory.Delete(Path.GetDirectoryName(pdf)!, recursive: true); }
    }

    [Fact]
    public async Task APdfCachedBeforeTheFontRulesIsNotServed()
    {
        const string name = "Live.docx";
        var source = Path.Combine(root.FullName, name);
        File.WriteAllText(source, "contents");
        var cache = Path.Combine(root.FullName, "cache");
        Task<string?> Preview() => PdfConversionService.GetOrCreatePdfAsync(source, name, cache, async (_, _, output) =>
        {
            await File.WriteAllTextAsync(output, "right font");
            return output;
        });
        var current = (await Preview())!;
        File.Delete(current);
        // The name the version before this one gave it: the content's fingerprint and nothing else.
        var digest = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(source)));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(current)!, digest + ".pdf"), "wrong font");

        Assert.Equal("right font", File.ReadAllText((await Preview())!));
    }

    [Fact]
    public void TheProfileIsRepairedWhenItsFontRulesAreMissingAndOtherwiseLeftAlone()
    {
        var profile = Path.Combine(root.FullName, "a folder", "profile");
        var settings = Path.Combine(profile, "user", "registrymodifications.xcu");

        Assert.Contains("/a%20folder/profile", LibreOfficeProfile.Prepare(profile));
        Assert.Equal(LibreOfficeProfile.Settings, File.ReadAllText(settings));

        // LibreOffice adds settings of its own to the file; those are kept.
        var extended = LibreOfficeProfile.Settings.Replace("</oor:items>", "<!-- more --></oor:items>");
        File.WriteAllText(settings, extended);
        LibreOfficeProfile.Prepare(profile);
        Assert.Equal(extended, File.ReadAllText(settings));

        File.WriteAllText(settings, "<oor:items/>");
        LibreOfficeProfile.Prepare(profile);
        Assert.Equal(LibreOfficeProfile.Settings, File.ReadAllText(settings));
    }

    /// <summary>The fonts named the way Word names them: the theme for the defaults, the run for Aptos Narrow.</summary>
    private static void WriteAptosWordFile(string path)
    {
        const string w = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
        const string office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string type = "application/vnd.openxmlformats-officedocument";
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Part(string name, string xml)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + xml);
        }
        Part("[Content_Types].xml", $"""
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
            <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/>
            <Override PartName="/word/document.xml" ContentType="{type}.wordprocessingml.document.main+xml"/>
            <Override PartName="/word/styles.xml" ContentType="{type}.wordprocessingml.styles+xml"/>
            <Override PartName="/word/theme/theme1.xml" ContentType="{type}.theme+xml"/></Types>
            """);
        Part("_rels/.rels", $"""
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{office}/officeDocument" Target="word/document.xml"/></Relationships>
            """);
        Part("word/_rels/document.xml.rels", $"""
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{office}/styles" Target="styles.xml"/><Relationship Id="rId2" Type="{office}/theme" Target="theme/theme1.xml"/></Relationships>
            """);
        Part("word/theme/theme1.xml", """
            <a:theme xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" name="Office"><a:themeElements><a:fontScheme name="Office">
            <a:majorFont><a:latin typeface="Aptos Display"/><a:ea typeface=""/><a:cs typeface=""/></a:majorFont>
            <a:minorFont><a:latin typeface="Aptos"/><a:ea typeface=""/><a:cs typeface=""/></a:minorFont></a:fontScheme></a:themeElements></a:theme>
            """);
        Part("word/styles.xml", $"""
            <w:styles {w}><w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:asciiTheme="minorHAnsi" w:hAnsiTheme="minorHAnsi"/><w:sz w:val="24"/></w:rPr></w:rPrDefault></w:docDefaults>
            <w:style w:type="paragraph" w:default="1" w:styleId="Normal"><w:name w:val="Normal"/></w:style>
            <w:style w:type="paragraph" w:styleId="Heading1"><w:name w:val="heading 1"/><w:basedOn w:val="Normal"/><w:rPr><w:rFonts w:asciiTheme="majorHAnsi" w:hAnsiTheme="majorHAnsi"/><w:sz w:val="40"/></w:rPr></w:style></w:styles>
            """);
        Part("word/document.xml", $"""
            <w:document {w}><w:body>
            <w:p><w:pPr><w:pStyle w:val="Heading1"/></w:pPr><w:r><w:t>Heading</w:t></w:r></w:p>
            <w:p><w:r><w:t>Body</w:t></w:r></w:p>
            <w:p><w:r><w:rPr><w:b/></w:rPr><w:t>Bold</w:t></w:r></w:p>
            <w:p><w:r><w:rPr><w:rFonts w:ascii="Aptos Narrow" w:hAnsi="Aptos Narrow"/></w:rPr><w:t>Narrow</w:t></w:r></w:p>
            </w:body></w:document>
            """);
    }

    public void Dispose() => root.Delete(recursive: true);
}
