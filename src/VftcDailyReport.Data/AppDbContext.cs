using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace VftcDailyReport.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<ItemField> ItemFields => Set<ItemField>();
    public DbSet<DailyEntry> Entries => Set<DailyEntry>();
    public DbSet<DailyEntryValue> EntryValues => Set<DailyEntryValue>();
    public DbSet<ReportLine> ReportLines => Set<ReportLine>();
    public DbSet<LetterPadSettings> LetterPad => Set<LetterPadSettings>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppUser>(u =>
        {
            u.ToTable("Users");
            u.Property(x => x.FullName).HasMaxLength(150).IsRequired();
            u.Property(x => x.Email).HasMaxLength(256).IsRequired();
            u.Property(x => x.NormalizedEmail).HasMaxLength(256).IsRequired();
            u.HasIndex(x => x.NormalizedEmail).IsUnique();
            u.Property(x => x.Designation).HasMaxLength(150).IsRequired();
            u.Property(x => x.PasswordHash).HasMaxLength(100).IsRequired();
            u.Property(x => x.Role).HasConversion<string>().HasMaxLength(10);
            u.Property(x => x.AllowedModules); // stored as a JSON array
            u.Property(x => x.Permissions);    // stored as a JSON array
            u.Property(x => x.Mobile).HasMaxLength(15).IsUnicode(false);
            u.HasIndex(x => x.Mobile).IsUnique().HasFilter("[Mobile] IS NOT NULL");
            u.Property(x => x.LegacyId).HasMaxLength(24);
            u.HasIndex(x => x.LegacyId).IsUnique().HasFilter("[LegacyId] IS NOT NULL");
            u.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<Item>(i =>
        {
            i.ToTable("Items");
            i.Property(x => x.Key).HasMaxLength(32).IsUnicode(false).IsRequired();
            i.HasIndex(x => x.Key).IsUnique();
            i.Property(x => x.NameNe).HasMaxLength(150).IsRequired();
            i.Property(x => x.NameEn).HasMaxLength(150).IsRequired();
            i.Property(x => x.ShortNe).HasMaxLength(60);
            i.Property(x => x.ShortEn).HasMaxLength(60);
            i.Property(x => x.HintNe).HasMaxLength(300);
            i.Property(x => x.HintEn).HasMaxLength(300);
            i.Property(x => x.Icon).HasMaxLength(40).IsUnicode(false);
            i.Property(x => x.Color).HasMaxLength(16).IsUnicode(false);
            i.HasMany(x => x.Fields).WithOne().HasForeignKey(f => f.ItemId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ItemField>(f =>
        {
            f.ToTable("ItemFields");
            f.Property(x => x.Key).HasMaxLength(32).IsUnicode(false).IsRequired();
            f.HasIndex(x => new { x.ItemId, x.Key }).IsUnique();
            f.Property(x => x.LabelNe).HasMaxLength(100).IsRequired();
            f.Property(x => x.LabelEn).HasMaxLength(100).IsRequired();
        });

        b.Entity<DailyEntry>(e =>
        {
            e.ToTable("DailyEntries");
            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.EntryDate, x.ItemId });
            e.HasIndex(x => x.CreatedAtUtc);
            e.Property(x => x.LegacyId).HasMaxLength(24);
            e.HasIndex(x => x.LegacyId).IsUnique().HasFilter("[LegacyId] IS NOT NULL");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.UpdatedBy).WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.NoAction);
            e.HasMany(x => x.Values).WithOne(v => v.Entry).HasForeignKey(v => v.EntryId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<DailyEntryValue>(v =>
        {
            v.ToTable("DailyEntryValues", t => t.HasCheckConstraint("CK_DailyEntryValues_NotNegative", "[Value] >= 0"));
            v.HasKey(x => new { x.EntryId, x.FieldId });
            v.Property(x => x.Value).HasPrecision(14, 2);
            v.HasOne(x => x.Field).WithMany().HasForeignKey(x => x.FieldId).OnDelete(DeleteBehavior.Restrict);
            v.HasIndex(x => x.FieldId);
        });

        b.Entity<LetterPadSettings>(l =>
        {
            l.ToTable("LetterPad");
            l.Property(x => x.HeaderContentType).HasMaxLength(40).IsUnicode(false);
            l.Property(x => x.FooterContentType).HasMaxLength(40).IsUnicode(false);
            l.Property(x => x.FooterText).HasMaxLength(500);
        });

        b.Entity<ReportLine>(r =>
        {
            r.ToTable("ReportLines");
            r.Property(x => x.Name).HasMaxLength(200).IsRequired();
            r.Property(x => x.NayaSources);      // JSON arrays
            r.Property(x => x.NabikaranSources);
        });
    }
}

/// <summary>For <c>dotnet ef</c>: builds the context without the web host.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=VftcDailyReport;Trusted_Connection=True;TrustServerCertificate=True")
        .Options);
}
