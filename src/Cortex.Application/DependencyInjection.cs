using Cortex.Application.Auth;
using Cortex.Application.Authorization;
using Cortex.Application.Catalog;
using Cortex.Application.Documents;
using Cortex.Application.Ingestion;
using Cortex.Application.Organizations;
using Cortex.Application.Subscriptions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using FluentValidation;

namespace Cortex.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<Cortex.Application.Widgets.WidgetService>();
        services.AddScoped<Cortex.Application.Widgets.WidgetChatService>();
        services.AddScoped<AuthService>();
        services.AddScoped<OrganizationAuthorizer>();
        services.AddSingleton<CatalogSyncSignal>();
        services.AddScoped<CatalogIntegrationService>();
        services.AddScoped<CatalogSyncService>();
        services.AddScoped<CatalogProductService>();
        services.AddScoped<CatalogRecommendationService>();
        services.AddScoped<Websites.WebsiteService>();
        services.AddScoped<IWidgetRecommendations>(sp => sp.GetRequiredService<CatalogRecommendationService>());
        services.AddScoped<OrganizationService>();
        services.AddScoped<MemberService>();
        services.AddScoped<InvitationService>();
        services.AddScoped<SubscriptionService>();
        services.AddScoped<EntitlementService>();
        services.AddScoped<DocumentService>();
        services.AddScoped<IngestionService>();
        services.AddValidatorsFromAssemblyContaining<AuthService>();
        return services;
    }
}
