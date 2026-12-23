using Cortex.Application.Interfaces;
using Cortex.Infrastructure.Auth;
using Cortex.Infrastructure.Auth.Settings;
using Cortex.Infrastructure.Billing;
using Cortex.Infrastructure.Billing.Settings;
using Cortex.Infrastructure.Catalog;
using Cortex.Infrastructure.Messaging;
using Cortex.Infrastructure.Messaging.Settings;
using Cortex.Infrastructure.Persistence;
using Cortex.Infrastructure.Repositories;
using Cortex.Infrastructure.Storage;
using Cortex.Infrastructure.Storage.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Cortex.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration,
        IHostEnvironment? environment = null)
    {
        services.AddDbContext<CortexDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("DefaultConnection")));

        services.Configure<JwtSettings>(configuration.GetSection("Jwt"));
        services.Configure<GoogleAuthSettings>(configuration.GetSection("GoogleAuth"));
        services.Configure<BrevoSettings>(configuration.GetSection("Brevo"));
        services.Configure<FrontendSettings>(configuration.GetSection("Frontend"));
        services.Configure<StripeSettings>(configuration.GetSection("Stripe"));
        services.Configure<S3Settings>(configuration.GetSection("S3"));
        services.Configure<SqsSettings>(configuration.GetSection("Sqs"));
        services.AddCatalog(configuration, environment?.IsDevelopment() == true);

        services.AddHttpClient<IWidgetAnswerProvider, Widgets.WidgetAnswerProvider>(client =>
        {
            client.BaseAddress = new Uri((configuration["Widget:AiBaseUrl"] ?? "http://localhost:8000").TrimEnd('/') + "/");
            client.MaxResponseContentBufferSize = 2 * 1024 * 1024;
        });
        services.AddScoped<ConversationStore>();
        services.AddScoped<IConversationStore>(sp => sp.GetRequiredService<ConversationStore>());
        services.AddHostedService<ConversationCleanup>();
        services.AddScoped<IWidgetRepository, WidgetRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IUserAccountRepository, UserAccountRepository>();
        services.AddScoped<IEmailVerificationTokenRepository, EmailVerificationTokenRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IOrganizationRepository, OrganizationRepository>();
        services.AddScoped<IOrganizationMembershipRepository, OrganizationMembershipRepository>();
        services.AddScoped<IOrganizationInvitationRepository, OrganizationInvitationRepository>();
        services.AddScoped<IPlanRepository, PlanRepository>();
        services.AddScoped<IOrganizationSubscriptionRepository, OrganizationSubscriptionRepository>();
        services.AddScoped<IUsageRepository, UsageRepository>();
        services.AddScoped<IDocumentRepository, DocumentRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<ITokenService, JwtTokenService>();
        services.AddScoped<IExternalIdentityTokenValidator, GoogleIdentityTokenValidator>();
        services.AddScoped<IPasswordHasher, BcryptPasswordHasher>();
        services.AddScoped<IEmailService, BrevoEmailService>();
        services.AddSingleton<IBillingProvider, StripeBillingProvider>();
        services.AddSingleton<IFileStorage, S3FileStorage>();
        services.AddSingleton<SqsClientFactory>();
        services.AddSingleton<IIngestionQueue, SqsIngestionQueue>();
        services.AddHostedService<IngestionDispatcher>();
        services.AddHostedService<IngestionResultsConsumer>();

        services.AddHttpClient("Brevo", (sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<BrevoSettings>>().Value;
            client.BaseAddress = new Uri("https://api.brevo.com");
            client.DefaultRequestHeaders.Add("api-key", settings.ApiKey);
        });

        return services;
    }
}

