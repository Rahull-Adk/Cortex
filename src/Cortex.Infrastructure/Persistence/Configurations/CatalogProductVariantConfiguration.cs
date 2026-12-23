using Cortex.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cortex.Infrastructure.Persistence.Configurations;

public sealed class CatalogProductVariantConfiguration : IEntityTypeConfiguration<CatalogProductVariant>
{
    public void Configure(EntityTypeBuilder<CatalogProductVariant> builder)
    {
        builder.ToTable("catalog_product_variants");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.ProductId).HasColumnName("product_id");
        builder.Property(x => x.ExternalId).HasColumnName("external_id").HasMaxLength(256);
        builder.Property(x => x.Sku).HasColumnName("sku").HasMaxLength(256);
        builder.Property(x => x.Price).HasColumnName("price").HasPrecision(19, 4);
        builder.Property(x => x.Currency).HasColumnName("currency").HasMaxLength(3);
        builder.Property(x => x.StockQuantity).HasColumnName("stock_quantity");
        builder.Property(x => x.IsAvailable).HasColumnName("is_available");
        builder.Property(x => x.Attributes).HasColumnName("attributes").HasColumnType("jsonb");
        builder.Property(x => x.IsActive).HasColumnName("is_active");
        builder.Property(x => x.LastSyncedAt).HasColumnName("last_synced_at");
        builder.HasIndex(x => new { x.ProductId, x.ExternalId }).IsUnique();
        builder.HasOne<CatalogProduct>().WithMany(x => x.Variants).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
    }
}
