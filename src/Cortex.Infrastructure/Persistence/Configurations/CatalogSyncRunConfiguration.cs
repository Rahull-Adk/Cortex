using Cortex.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cortex.Infrastructure.Persistence.Configurations;

public sealed class CatalogSyncRunConfiguration : IEntityTypeConfiguration<CatalogSyncRun>
{
    public void Configure(EntityTypeBuilder<CatalogSyncRun> builder)
    {
        builder.ToTable("catalog_sync_runs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.IntegrationId).HasColumnName("integration_id");
        builder.Property(x => x.ConfigurationVersion).HasColumnName("configuration_version");
        builder.Property(x => x.Trigger).HasColumnName("trigger").HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.QueuedAt).HasColumnName("queued_at");
        builder.Property(x => x.StartedAt).HasColumnName("started_at");
        builder.Property(x => x.CompletedAt).HasColumnName("completed_at");
        builder.Property(x => x.Imported).HasColumnName("imported");
        builder.Property(x => x.Updated).HasColumnName("updated");
        builder.Property(x => x.Deactivated).HasColumnName("deactivated");
        builder.Property(x => x.Rejected).HasColumnName("rejected");
        builder.Property(x => x.ErrorSummary).HasColumnName("error_summary").HasMaxLength(512);
        builder.Property(x => x.LeaseId).HasColumnName("lease_id").IsConcurrencyToken();
        builder.Property(x => x.LeaseUntil).HasColumnName("lease_until");
        builder.HasIndex(x => new { x.IntegrationId, x.QueuedAt });
        builder.HasIndex(x => x.IntegrationId).IsUnique().HasFilter("status IN ('Pending', 'Running')");
        builder.HasOne<CatalogIntegration>().WithMany().HasForeignKey(x => x.IntegrationId).OnDelete(DeleteBehavior.Cascade);
    }
}
