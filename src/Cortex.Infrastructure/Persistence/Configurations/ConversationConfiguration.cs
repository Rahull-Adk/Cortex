using Cortex.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cortex.Infrastructure.Persistence.Configurations;

public sealed class ConversationConfiguration : IEntityTypeConfiguration<WidgetVisitor>,
    IEntityTypeConfiguration<WidgetConversation>, IEntityTypeConfiguration<WidgetMessage>
{
    public void Configure(EntityTypeBuilder<WidgetVisitor> b)
    {
        b.ToTable("widget_visitors");
        b.HasOne<Widget>().WithMany().HasForeignKey(x => x.WidgetId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.LastSeenAt);
        b.Property(x => x.LeaseId).IsConcurrencyToken();
        Columns(b);
    }

    public void Configure(EntityTypeBuilder<WidgetConversation> b)
    {
        b.ToTable("widget_conversations");
        b.HasOne<WidgetVisitor>().WithMany().HasForeignKey(x => x.VisitorId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.VisitorId, x.UpdatedAt, x.Id });
        b.HasIndex(x => x.UpdatedAt);
        Columns(b);
    }

    public void Configure(EntityTypeBuilder<WidgetMessage> b)
    {
        b.ToTable("widget_messages");
        b.HasOne<WidgetConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.ConversationId, x.Sequence }).IsUnique();
        b.HasIndex(x => new { x.RequestId, x.ConversationId, x.Role }).IsUnique();
        Columns(b);
    }

    private static void Columns<T>(EntityTypeBuilder<T> b) where T : class
    {
        foreach (var property in b.Metadata.GetProperties())
            property.SetColumnName(System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name));
    }
}
