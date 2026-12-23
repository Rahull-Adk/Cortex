using Cortex.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cortex.Infrastructure.Persistence.Configurations;

public sealed class CatalogIntegrationConfiguration : IEntityTypeConfiguration<CatalogIntegration>
{
    public void Configure(EntityTypeBuilder<CatalogIntegration> builder)
    {
        builder.ToTable("catalog_integrations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.OrganizationId).HasColumnName("organization_id");
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(120);
        builder.Property(x => x.SourceType).HasColumnName("source_type").HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.BaseUrl).HasColumnName("base_url").HasMaxLength(512);
        builder.Property(x => x.ProductsPath).HasColumnName("products_path").HasMaxLength(1024);
        builder.Property(x => x.ProductDetailPath).HasColumnName("product_detail_path").HasMaxLength(1024);
        builder.Property(x => x.AuthenticationType).HasColumnName("authentication_type").HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.EncryptedCredentials).HasColumnName("encrypted_credentials");
        builder.Property(x => x.Configuration).HasColumnName("configuration").HasColumnType("jsonb");
        builder.Property(x => x.SyncIntervalMinutes).HasColumnName("sync_interval_minutes");
        builder.Property(x => x.IsEnabled).HasColumnName("is_enabled");
        builder.Property(x => x.Version).HasColumnName("version").IsConcurrencyToken();
        builder.Property(x => x.LastSuccessfulSyncAt).HasColumnName("last_successful_sync_at");
        builder.Property(x => x.NextSyncAt).HasColumnName("next_sync_at");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.HasIndex(x => x.OrganizationId).IsUnique();
        builder.HasIndex(x => x.NextSyncAt).HasFilter("is_enabled");
        builder.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}
