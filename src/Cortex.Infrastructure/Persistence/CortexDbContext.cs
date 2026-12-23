using Cortex.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Cortex.Infrastructure.Persistence;

public class CortexDbContext : DbContext
{
    public CortexDbContext(DbContextOptions<CortexDbContext> options) : base(options) { }

    public DbSet<Widget> Widgets => Set<Widget>();
    public DbSet<User> Users => Set<User>();
    public DbSet<UserAccount> UserAccounts => Set<UserAccount>();
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<OrganizationMembership> OrganizationMemberships => Set<OrganizationMembership>();
    public DbSet<EmailVerificationToken> EmailVerificationTokens => Set<EmailVerificationToken>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<OrganizationInvitation> OrganizationInvitations => Set<OrganizationInvitation>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<OrganizationSubscription> OrganizationSubscriptions => Set<OrganizationSubscription>();
    public DbSet<AiUsagePeriod> AiUsagePeriods => Set<AiUsagePeriod>();
    public DbSet<OrganizationStorageUsage> OrganizationStorageUsage => Set<OrganizationStorageUsage>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<CatalogIntegration> CatalogIntegrations => Set<CatalogIntegration>();
    public DbSet<CatalogProduct> CatalogProducts => Set<CatalogProduct>();
    public DbSet<CatalogProductVariant> CatalogProductVariants => Set<CatalogProductVariant>();
    public DbSet<CatalogSyncRun> CatalogSyncRuns => Set<CatalogSyncRun>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CortexDbContext).Assembly);
    }
}
