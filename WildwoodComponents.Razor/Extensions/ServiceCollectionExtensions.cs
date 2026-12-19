using System.Net.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using WildwoodComponents.Razor.Authentication;
using WildwoodComponents.Razor.Services;
using WildwoodComponents.Shared.Http;

namespace WildwoodComponents.Razor.Extensions;

/// <summary>
/// Extension methods for IServiceCollection to register WildwoodComponents.Razor services
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds WildwoodComponents.Razor services with a base URL
    /// </summary>
    public static IServiceCollection AddWildwoodComponentsRazor(this IServiceCollection services, string baseUrl)
    {
        return AddWildwoodComponentsRazor(services, config =>
        {
            config.BaseUrl = baseUrl;
        });
    }

    /// <summary>
    /// Adds WildwoodComponents.Razor services reading from IConfiguration
    /// </summary>
    public static IServiceCollection AddWildwoodComponentsRazor(this IServiceCollection services, IConfiguration configuration, string configSection = "WildwoodAPI")
    {
        return AddWildwoodComponentsRazor(services, options =>
        {
            var section = configuration.GetSection(configSection);

            var baseUrl = section["BaseUrl"];
            if (!string.IsNullOrEmpty(baseUrl))
                options.BaseUrl = baseUrl;

            var apiKey = section["ApiKey"];
            if (!string.IsNullOrEmpty(apiKey))
                options.ApiKey = apiKey;

            var appId = section["AppId"];
            if (!string.IsNullOrEmpty(appId))
                options.AppId = appId;

            if (bool.TryParse(section["EnableDetailedErrors"], out var enableDetailedErrors))
                options.EnableDetailedErrors = enableDetailedErrors;

            if (int.TryParse(section["RequestTimeoutSeconds"], out var timeoutSeconds))
                options.RequestTimeoutSeconds = timeoutSeconds;

            if (bool.TryParse(section["EnableRetry"], out var enableRetry))
                options.EnableRetry = enableRetry;

            if (int.TryParse(section["MaxRetryAttempts"], out var maxRetryAttempts))
                options.MaxRetryAttempts = maxRetryAttempts;

            var appVersion = section["AppVersion"];
            if (!string.IsNullOrEmpty(appVersion))
                options.AppVersion = appVersion;
        });
    }

    /// <summary>
    /// Adds WildwoodComponents.Razor services with configuration action
    /// </summary>
    public static IServiceCollection AddWildwoodComponentsRazor(this IServiceCollection services, Action<WildwoodComponentsRazorOptions> configureOptions)
    {
        var options = new WildwoodComponentsRazorOptions();
        configureOptions(options);

        services.Configure(configureOptions);
        services.AddSingleton(options);

        if (!services.Any(s => s.ServiceType == typeof(IHttpClientFactory)))
        {
            services.AddHttpClient();
        }

        // Used by the feedback service to cache the per-app widget config (fetched on every page
        // render). Idempotent — AddMemoryCache uses TryAdd, so it won't clobber a consumer's setup.
        services.AddMemoryCache();

        // Register named HttpClient for WildwoodAPI calls
        var httpClientBuilder = services.AddHttpClient("WildwoodAPI", client =>
        {
            client.BaseAddress = new Uri(options.BaseUrl);
            if (!string.IsNullOrEmpty(options.ApiKey))
            {
                client.DefaultRequestHeaders.Add("X-API-Key", options.ApiKey);
            }
            client.Timeout = TimeSpan.FromSeconds(options.RequestTimeoutSeconds);
        });

        // Which failures are retried matches @wildwood/core and WildwoodCore: 5xx and network
        // failures only, idempotent methods only, never a timeout or cancellation. Note that
        // the client's Timeout above spans the whole handler chain, so attempts and backoff
        // share one budget rather than each attempt getting a fresh one as in the JS client.
        if (options.EnableRetry)
        {
            httpClientBuilder.AddHttpMessageHandler(serviceProvider => new WildwoodRetryHandler(
                options.MaxRetryAttempts,
                serviceProvider.GetService<ILogger<WildwoodRetryHandler>>()));
        }

        // A 403 TWO_FACTOR_ENROLLMENT_REQUIRED marks the calling user's session restricted (and
        // raises the app-wide IWildwoodApiEvents event Blazor raises too).
        services.AddHttpContextAccessor();
        services.TryAddSingleton<WildwoodComponents.Shared.Http.IWildwoodApiEvents, WildwoodComponents.Shared.Http.WildwoodApiEvents>();
        httpClientBuilder.AddHttpMessageHandler(serviceProvider => new WildwoodTwoFactorEnrollmentHandler(
            serviceProvider.GetRequiredService<IHttpContextAccessor>(),
            serviceProvider.GetRequiredService<WildwoodComponents.Shared.Http.IWildwoodApiEvents>()));

        // In dev mode, accept self-signed certificates for localhost WildwoodAPI
        if (options.EnableDetailedErrors)
        {
            httpClientBuilder.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, _, _, sslPolicyErrors) =>
                    sslPolicyErrors == SslPolicyErrors.None
                    || options.BaseUrl.Contains("localhost", StringComparison.OrdinalIgnoreCase)
            });
        }

        // Register services
        RegisterServices(services, options);

        return services;
    }

    /// <summary>
    /// Registers WildwoodCookieAuthenticationEvents for DI.
    /// Call this in addition to AddWildwoodComponentsRazor when using cookie auth with token management.
    /// Then set options.EventsType = typeof(WildwoodCookieAuthenticationEvents) in your cookie config.
    /// </summary>
    public static IServiceCollection AddWildwoodCookieAuthEvents(this IServiceCollection services)
    {
        services.AddScoped<WildwoodCookieAuthenticationEvents>();
        return services;
    }

    private static void RegisterServices(IServiceCollection services, WildwoodComponentsRazorOptions options)
    {
        // Session manager (manages JWT tokens and sessions for server-side use)
        services.AddScoped<IWildwoodSessionManager, WildwoodSessionManager>();

        // Authentication service
        services.AddScoped<IWildwoodAuthService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodAuthService>>();
            return new WildwoodAuthService(httpClient, sessionManager, logger, options.AppId ?? string.Empty, options.AppVersion);
        });

        // AI Proxy service
        services.AddScoped<IWildwoodAIProxyService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodAIProxyService>>();
            return new WildwoodAIProxyService(httpClient, sessionManager, logger, options.AppId);
        });

        // App Tier service. Also backs the /api/wildwood-regsub proxy (pack checkout, the pack
        // lifecycle, the 3-D Secure plan change, trial eligibility and the public catalog): those
        // methods put the session's bearer on the request, never on this shared client.
        services.AddScoped<IWildwoodAppTierService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodAppTierService>>();
            return new WildwoodAppTierService(httpClient, sessionManager, logger);
        });

        // The public catalog, behind a 60-second shared cache. Every pricing surface on a page
        // reads one pair of requests instead of one each, and a FAILED load is never cached — so
        // "pricing is unavailable right now" lasts until the next render, not for a minute.
        services.AddScoped<IWildwoodPublicCatalogService>(sp =>
        {
            var appTiers = sp.GetRequiredService<IWildwoodAppTierService>();
            var cache = sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
            var logger = sp.GetRequiredService<ILogger<WildwoodPublicCatalogService>>();
            return new WildwoodPublicCatalogService(appTiers, cache, logger);
        });

        // Payment service
        services.AddScoped<IWildwoodPaymentService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodPaymentService>>();
            return new WildwoodPaymentService(httpClient, sessionManager, logger);
        });

        // Registration service. Also backs the /api/wildwood-regsub token-detail routes, which are
        // anonymous because registration happens before there is a session.
        services.AddScoped<IWildwoodRegistrationService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodRegistrationService>>();
            return new WildwoodRegistrationService(httpClient, sessionManager, logger, options.AppId ?? string.Empty);
        });

        // Messaging service
        services.AddScoped<IWildwoodMessagingService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodMessagingService>>();
            return new WildwoodMessagingService(httpClient, sessionManager, logger);
        });

        // Two-Factor Settings service
        services.AddScoped<IWildwoodTwoFactorSettingsService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodTwoFactorSettingsService>>();
            return new WildwoodTwoFactorSettingsService(httpClient, sessionManager, logger, options.AppId);
        });

        // Disclaimer service
        services.AddScoped<IWildwoodDisclaimerService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodDisclaimerService>>();
            return new WildwoodDisclaimerService(httpClient, sessionManager, logger);
        });

        // AI Chat service
        services.AddScoped<IWildwoodAIChatService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodAIChatService>>();
            return new WildwoodAIChatService(httpClient, sessionManager, logger);
        });

        // AI Flows (LangGraph) service
        services.AddScoped<IWildwoodAIFlowService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodAIFlowService>>();
            return new WildwoodAIFlowService(httpClient, sessionManager, logger);
        });

        // Tenant Documents service
        services.AddScoped<IWildwoodDocumentService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodDocumentService>>();
            return new WildwoodDocumentService(httpClient, sessionManager, logger);
        });

        // Feedback service
        services.AddScoped<IWildwoodFeedbackService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodFeedbackService>>();
            var cache = sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
            return new WildwoodFeedbackService(httpClient, sessionManager, logger, cache);
        });

        // Notification inbox service (backend-connected persisted inbox + delivery preferences).
        // Distinct from the transient toast surface; backs the /api/wildwood-notifications proxy.
        services.AddScoped<IWildwoodNotificationInboxService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodNotificationInboxService>>();
            return new WildwoodNotificationInboxService(httpClient, sessionManager, logger);
        });

        // Account deletion and data export (GDPR) for the signed-in user; backs the
        // /api/wildwood-account proxy that the AccountDeletion ViewComponent calls.
        services.AddScoped<IWildwoodAccountService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodAccountService>>();
            return new WildwoodAccountService(httpClient, sessionManager, logger);
        });

        // Consent service (anonymous endpoints; the ConsentBanner client engine calls them directly,
        // this is provided for parity and same-origin proxy scenarios).
        services.AddScoped<IWildwoodConsentService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var logger = sp.GetRequiredService<ILogger<WildwoodConsentService>>();
            return new WildwoodConsentService(httpClient, logger);
        });

        // Campaign Attribution claim service: backs the /api/wildwood-attribution proxy, which forwards a signed-in
        // session's captured touches to WildwoodAPI with the session token (the JWT never reaches the browser).
        services.AddScoped<IWildwoodAttributionService>(sp =>
        {
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("WildwoodAPI");
            var sessionManager = sp.GetRequiredService<IWildwoodSessionManager>();
            var logger = sp.GetRequiredService<ILogger<WildwoodAttributionService>>();
            return new WildwoodAttributionService(httpClient, sessionManager, logger, options.AppId ?? string.Empty);
        });
    }
}

/// <summary>
/// Configuration options for WildwoodComponents.Razor
/// </summary>
public class WildwoodComponentsRazorOptions
{
    /// <summary>
    /// Base URL for the WildwoodAPI server
    /// </summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// API key for authentication with WildwoodAPI
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// Application ID for configuration loading
    /// </summary>
    public string? AppId { get; set; }

    /// <summary>
    /// Enable detailed error logging
    /// </summary>
    public bool EnableDetailedErrors { get; set; } = true;

    /// <summary>
    /// Timeout for HTTP requests in seconds
    /// </summary>
    public int RequestTimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// Enable automatic retry on 5xx/network failure (default true). Applies only to
    /// idempotent methods (GET/HEAD/OPTIONS/PUT/DELETE); POST and PATCH are never
    /// replayed, and timeouts are never retried. See <see cref="WildwoodRetryHandler"/>.
    /// </summary>
    public bool EnableRetry { get; set; } = true;

    /// <summary>
    /// Maximum attempts including the first (default 3).
    /// </summary>
    public int MaxRetryAttempts { get; set; } = 3;

    /// <summary>
    /// Application version string sent with auth requests.
    /// Default: "1.0.0"
    /// </summary>
    public string AppVersion { get; set; } = "1.0.0";
}
