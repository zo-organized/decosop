using System.Security.Cryptography;
using System.Text;

namespace DecoSOP.Services;

/// <summary>
/// The app's own LibreOffice user profile for previews. Word's present default fonts (Aptos) come from
/// Word's private download folder and are not installed in Windows, so LibreOffice picks a substitute
/// of its own, which can be a heavy decorative or a Times-like font. This profile tells it which font
/// to use instead: Carlito, which LibreOffice installs itself.
/// </summary>
internal static class LibreOfficeProfile
{
    private const string Substitute = "Carlito";
    private static readonly string[] ReplacedFonts = ["Aptos", "Aptos Display", "Aptos Narrow"];

    internal static readonly string Settings = BuildSettings();

    /// <summary>Part of every cached preview's name, so previews made with other font rules are never served.</summary>
    internal static readonly string Version =
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Settings)))[..8];

    /// <summary>Makes sure the profile holds the font rules, and returns LibreOffice's argument for using it.</summary>
    internal static string Prepare(string profileDirectory)
    {
        var settingsFile = Path.Combine(profileDirectory, "user", "registrymodifications.xcu");
        // LibreOffice rewrites this file with its own settings added. Replacing it every time would
        // make each preview about a second slower, so only do it when the rules are missing.
        if (!File.Exists(settingsFile) || !HasRules(File.ReadAllText(settingsFile)))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsFile)!);
            File.WriteAllText(settingsFile, Settings);
        }
        return $"-env:UserInstallation={new Uri(Path.GetFullPath(profileDirectory)).AbsoluteUri}";
    }

    private static bool HasRules(string settings) =>
        ReplacedFonts.Append(Substitute).All(font => settings.Contains($"<value>{font}</value>", StringComparison.Ordinal));

    private static string BuildSettings()
    {
        const string path = "/org.openoffice.Office.Common/Font/Substitution";
        var xml = new StringBuilder("""
            <?xml version="1.0" encoding="UTF-8"?>
            <oor:items xmlns:oor="http://openoffice.org/2001/registry" xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">

            """);
        xml.Append($"""<item oor:path="{path}"><prop oor:name="Replacement" oor:op="fuse"><value>true</value></prop></item>""").Append('\n');
        for (var i = 0; i < ReplacedFonts.Length; i++)
            xml.Append($"""<item oor:path="{path}/FontPairs"><node oor:name="_{i}" oor:op="replace">""")
               .Append($"""<prop oor:name="ReplaceFont"><value>{ReplacedFonts[i]}</value></prop>""")
               .Append($"""<prop oor:name="SubstituteFont"><value>{Substitute}</value></prop>""")
               .Append("""<prop oor:name="Always"><value>true</value></prop>""")
               .Append("""<prop oor:name="OnScreenOnly"><value>false</value></prop></node></item>""").Append('\n');
        return xml.Append("</oor:items>\n").ToString();
    }
}
