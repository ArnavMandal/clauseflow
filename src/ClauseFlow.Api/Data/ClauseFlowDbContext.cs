using ClauseFlow.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ClauseFlow.Api.Data;

public class ClauseFlowDbContext(DbContextOptions<ClauseFlowDbContext> options) : DbContext(options)
{
    public DbSet<Agreement> Agreements => Set<Agreement>();
    public DbSet<Insight> Insights => Set<Insight>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Agreement>(e =>
        {
            e.ToTable("agreements");
            // IDs are UUIDv7 values assigned in code, so EF must not treat a set key as "already saved".
            e.Property(a => a.Id).ValueGeneratedNever();
            e.Property(a => a.Title).HasMaxLength(200);
            e.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(a => a.Version).IsRowVersion();
            e.Property(a => a.AnalyzedBy).HasMaxLength(20);
            e.HasMany(a => a.Insights)
                .WithOne(i => i.Agreement)
                .HasForeignKey(i => i.AgreementId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<Insight>(e =>
        {
            e.ToTable("insights");
            e.Property(i => i.Id).ValueGeneratedNever();
            e.Property(i => i.Category).HasConversion<string>().HasMaxLength(20);
            e.Property(i => i.Risk).HasConversion<string>().HasMaxLength(10);
            e.Property(i => i.ReviewStatus).HasConversion<string>().HasMaxLength(10);
            e.Property(i => i.Title).HasMaxLength(200);
            e.Property(i => i.ReviewedBy).HasMaxLength(100);
            e.Property(i => i.ReviewNote).HasMaxLength(2000);
            e.Property(i => i.Version).IsRowVersion();
            e.HasIndex(i => i.AgreementId);
        });
    }
}
