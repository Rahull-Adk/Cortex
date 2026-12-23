using Cortex.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cortex.Infrastructure.Persistence.Configurations;

public sealed class CatalogProductConfiguration : IEntityTypeConfiguration<CatalogProduct>
{
    public void Configure(EntityTypeBuilder<CatalogProduct> builder)
    {
        builder.ToTable("catalog_products");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.IntegrationId).HasColumnName("integration_id");
        builder.Property(x => x.ExternalId).HasColumnName("external_id").HasMaxLength(256);
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(500);
        builder.Property(x => x.Description).HasColumnName("description");
        builder.Property(x => x.Category).HasColumnName("category").HasMaxLength(256);
        builder.Property(x => x.Brand).HasColumnName("brand").HasMaxLength(256);
        builder.Property(x => x.Price).HasColumnName("price").HasPrecision(19, 4);
        builder.Property(x => x.Currency).HasColumnName("currency").HasMaxLength(3);
        builder.Property(x => x.ImageUrl).HasColumnName("image_url").HasMaxLength(2048);
        builder.Property(x => x.ProductUrl).HasColumnName("product_url").HasMaxLength(2048);
        builder.Property(x => x.StockQuantity).HasColumnName("stock_quantity");
        builder.Property(x => x.IsAvailable).HasColumnName("is_available");
        builder.Property(x => x.Attributes).HasColumnName("attributes").HasColumnType("jsonb");
        builder.Property(x => x.IsActive).HasColumnName("is_active");
        builder.Property(x => x.LastSyncedAt).HasColumnName("last_synced_at");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.HasIndex(x => new { x.IntegrationId, x.ExternalId }).IsUnique();
        builder.HasIndex(x => new { x.IntegrationId, x.Name, x.Id }).HasFilter("is_active");
        builder.HasOne<CatalogIntegration>().WithMany().HasForeignKey(x => x.IntegrationId).OnDelete(DeleteBehavior.Cascade);
    }
}
