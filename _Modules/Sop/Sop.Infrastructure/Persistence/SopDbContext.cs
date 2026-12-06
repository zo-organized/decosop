using Microsoft.EntityFrameworkCore;
using Sop.Domain;

namespace Sop.Infrastructure.Persistence;

/// <summary>
/// The Sop module's own tables. They live in the Binder database (decosop-online.db), next to
/// the pages they refer to, so a page save and its official version share one transaction
/// (spec §4.3). No foreign keys to Binder tables: modules refer to each other by ID only.
/// </summary>
public sealed class SopDbContext(DbContextOptions<SopDbContext> options) : DbContext(options)
{
    public DbSet<SopRecord> SopRecords => Set<SopRecord>();
    public DbSet<OfficialVersion> OfficialVersions => Set<OfficialVersion>();

    public const string RecordsTable = "SopRecords";
    public const string VersionsTable = "SopOfficialVersions";

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<SopRecord>(e =>
        {
            e.ToTable(RecordsTable);
            e.HasKey(s => s.SopId);
            e.Property(s => s.SopId).ValueGeneratedOnAdd();
            e.Property(s => s.State).HasConversion<string>().HasMaxLength(20);
            e.Property(s => s.Origin).HasConversion<string>().HasMaxLength(20);
            e.Property(s => s.Exception).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(s => s.PageId).IsUnique();
            e.HasIndex(s => s.SourceCatalogId);
            // Word paths are case-insensitive on Windows; the importer finds a source by its path.
            e.Property(s => s.SourceRelativePath).UseCollation("NOCASE");
            e.HasIndex(s => s.SourceRelativePath);
            e.HasIndex(s => s.State);
        });

        b.Entity<OfficialVersion>(e =>
        {
            e.ToTable(VersionsTable);
            e.HasKey(v => v.OfficialVersionId);
            e.Property(v => v.OfficialVersionId).ValueGeneratedOnAdd();
            e.Property(v => v.Reason).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(v => new { v.SopId, v.Number }).IsUnique();
            e.HasOne<SopRecord>().WithMany().HasForeignKey(v => v.SopId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
