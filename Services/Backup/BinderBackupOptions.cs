namespace DecoSOP.Services.Backup;

/// <summary>
/// Settings for the automatic verified Binder backup (spec §8.1 item 4, Appendix A 4.18), section
/// <c>BinderBackup</c>. With no <see cref="Folder"/> the backup does not run (it is set on DECO-HOST
/// once a folder outside the synced folders is chosen). <see cref="Keep"/> is how many verified
/// backups are kept; choose it after checking DECO-HOST's free space.
/// </summary>
public sealed class BinderBackupOptions
{
    public string Folder { get; set; } = "";
    public double IntervalHours { get; set; } = 24;
    public int Keep { get; set; } = 14;

    /// <summary>The office's own backup from 2026-12-03, kept until the Binder release passes; never written into.</summary>
    public static readonly string OfficeBackupFolder = @"C:\DecoSOP-backup-2026-12-03-070034";
}
