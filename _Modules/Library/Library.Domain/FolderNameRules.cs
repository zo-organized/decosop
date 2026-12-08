namespace Library.Domain;

/// <summary>
/// What a new synced folder may be called. The folder is real (on disk, then OneDrive), so the
/// name must be one Windows and OneDrive accept, and it must differ from its siblings ignoring
/// case, as both file systems do. Each answer is a sentence staff can act on.
/// </summary>
public static class FolderNameRules
{
    public const int MaxLength = 200;

    private static readonly char[] Forbidden = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    // Windows device names, reserved even with an extension ("CON.txt").
    private static readonly HashSet<string> Devices = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    // Names OneDrive and SharePoint refuse to sync.
    private static readonly HashSet<string> OneDriveReserved = new(StringComparer.OrdinalIgnoreCase) { ".lock", "desktop.ini" };

    /// <summary>Why <paramref name="name"/> can't be a folder name, or null when it can.</summary>
    public static string? Problem(string? name)
    {
        var n = name?.Trim() ?? "";
        if (n.Length == 0) return "Type a name for the new folder.";
        if (n.Length > MaxLength) return $"The folder name must be {MaxLength} characters or fewer.";
        if (n.IndexOfAny(Forbidden) >= 0 || n.Any(char.IsControl))
            return "A folder name can't contain any of these characters: < > : \" / \\ | ? *";
        if (n.EndsWith('.')) return "A folder name can't end with a full stop.";
        if (Devices.Contains(n.Split('.')[0]) || OneDriveReserved.Contains(n) || n.StartsWith("~$")
            || n.Contains("_vti_", StringComparison.OrdinalIgnoreCase))
            return $"\"{n}\" is a name Windows or OneDrive reserves. Choose another name.";
        return null;
    }

    /// <summary>Whether a sibling already has this name, ignoring case and surrounding spaces.</summary>
    public static bool IsTaken(IEnumerable<string> siblingNames, string name)
        => siblingNames.Any(s => string.Equals(s.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
}
