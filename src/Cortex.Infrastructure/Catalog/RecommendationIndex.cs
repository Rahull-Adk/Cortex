using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cortex.Infrastructure.Catalog;

// Each build has a private AI website_id. Keep retired rows until remote cleanup succeeds,
// including when the integration or its organization has been deleted.
internal sealed class RecommendationIndex
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid OrganizationId { get; init; }
    public Guid IntegrationId { get; init; }
    public Guid ConfigurationVersion { get; init; }
    public bool Ready { get; set; }
    public bool Retired { get; set; }
    public DateTime RetryAt { get; set; }
    public Guid? LeaseId { get; set; }
}

internal sealed class RecommendationIndexConfiguration : IEntityTypeConfiguration<RecommendationIndex>
{
    public void Configure(EntityTypeBuilder<RecommendationIndex> builder)
    {
        builder.ToTable("catalog_recommendation_indexes");
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasIndex(x => x.IntegrationId).IsUnique().HasFilter("ready AND NOT retired");
        builder.HasIndex(x => x.RetryAt);
        foreach (var property in builder.Metadata.GetProperties())
            property.SetColumnName(System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name));
    }
}
