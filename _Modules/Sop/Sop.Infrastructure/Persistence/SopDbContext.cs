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
    public DbSet<MigrationClosure> MigrationClosures => Set<MigrationClosure>();
    public DbSet<MigrationMember> MigrationMembers => Set<MigrationMember>();
    public DbSet<SourceResolution> SourceResolutions => Set<SourceResolution>();
    public DbSet<ArchiveBatch> ArchiveBatches => Set<ArchiveBatch>();
    public DbSet<ArchiveEntry> ArchiveEntries => Set<ArchiveEntry>();

    public const string RecordsTable = "SopRecords";
    public const string VersionsTable = "SopOfficialVersions";
    public const string ClosureTable = "SopMigrationClosure";
    public const string MembersTable = "SopMigrationMembers";
    public const string ResolutionsTable = "SopSourceResolutions";
    public const string BatchesTable = "SopArchiveBatches";
    public const string EntriesTable = "SopArchiveEntries";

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

        b.Entity<MigrationClosure>(e =>
        {
            e.ToTable(ClosureTable);
            e.HasKey(c => c.MigrationClosureId);
            e.Property(c => c.MigrationClosureId).ValueGeneratedNever();
            e.HasIndex(c => c.OperationId).IsUnique();
        });

        b.Entity<MigrationMember>(e =>
        {
            e.ToTable(MembersTable);
            e.HasKey(m => m.SopId);
            e.Property(m => m.SopId).ValueGeneratedNever();
            e.Property(m => m.Outcome).HasConversion<string>().HasMaxLength(20);
            e.HasOne<SopRecord>().WithOne().HasForeignKey<MigrationMember>(m => m.SopId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<SourceResolution>(e =>
        {
            e.ToTable(ResolutionsTable);
            e.HasKey(r => r.SourceResolutionId);
            e.Property(r => r.SourceResolutionId).ValueGeneratedOnAdd();
            e.Property(r => r.Kind).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(r => r.SopId);
            e.HasIndex(r => r.OperationId).IsUnique();
            e.HasOne<SopRecord>().WithMany().HasForeignKey(r => r.SopId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ArchiveBatch>(e =>
        {
            e.ToTable(BatchesTable);
            e.HasKey(x => x.ArchiveBatchId);
            e.Property(x => x.ArchiveBatchId).ValueGeneratedOnAdd();
            e.HasIndex(x => x.RequestKey).IsUnique();
            e.HasMany(x => x.Entries).WithOne().HasForeignKey(x => x.ArchiveBatchId).OnDelete(DeleteBehavior.Restrict);
            e.Navigation(x => x.Entries).UsePropertyAccessMode(PropertyAccessMode.Field);
            e.Ignore(x => x.IsComplete);
        });

        b.Entity<ArchiveEntry>(e =>
        {
            e.ToTable(EntriesTable);
            e.HasKey(x => x.ArchiveEntryId);
            e.Property(x => x.ArchiveEntryId).ValueGeneratedOnAdd();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Verification).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.SourceRelativePath).UseCollation("NOCASE");
            e.Property(x => x.SupersededReason).HasMaxLength(400);
            // At most one pending entry per SOP: a retry or a racing second batch can't claim it again,
            // while superseded history doesn't block a replacement batch. Matches the stored status text.
            e.HasIndex(x => x.SopId).IsUnique().HasFilter($"\"Status\" = '{nameof(ArchiveEntryStatus.Pending)}'")
                .HasDatabaseName(SopSchema.PendingArchiveEntryIndex);
            e.HasOne<SopRecord>().WithMany().HasForeignKey(x => x.SopId).OnDelete(DeleteBehavior.Restrict);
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
