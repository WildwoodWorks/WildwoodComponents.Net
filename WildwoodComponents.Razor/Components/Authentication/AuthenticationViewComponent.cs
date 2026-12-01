using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using WildwoodComponents.Razor.Models;
using WildwoodComponents.Razor.Services;

namespace WildwoodComponents.Razor.Components.Authentication;

/// <summary>
/// ViewComponent that renders a complete authentication UI (login, register, forgot password, 2FA).
/// Client-side JavaScript handles state transitions and AJAX calls to the consuming app's proxy endpoints.
/// Razor Pages equivalent of WildwoodComponents AuthenticationComponent.
/// </summary>
public class AuthenticationViewComponent : ViewComponent
{
    private readonly IWildwoodAuthService _authService;
    private readonly ILogger<AuthenticationViewComponent> _logger;

    public AuthenticationViewComponent(IWildwoodAuthService authService, ILogger<AuthenticationViewComponent> logger)
    {
        _authService = authService;
        _logger = logger;
    }

    /// <summary>
    /// Renders the authentication component
    /// </summary>
    /// <param name="returnUrl">URL to redirect to after successful login</param>
    /// <param name="proxyBaseUrl">Base URL for the auth proxy endpoints (default: /api/wildwood-auth)</param>
    /// <param name="allowRegistration">Whether to show the registration form</param>
    /// <param name="title">Card header title</param>
    /// <param name="subtitle">Card header subtitle</param>
    /// <param name="externalLoginPath">Path for external login redirect (default: /Account/ExternalLogin)</param>
    /// <param name="registerUrl">When set, the login footer's "Register" link navigates here instead of opening the component's own registration view (rendered as data-register-url). Still hidden when registration is off.</param>
    /// <param name="showPasskeySignIn">Show "Sign in with Passkey" when passkeys are enabled for the app and the browser supports WebAuthn. Needs the proxy's /passkey-options and /passkey-verify routes.</param>
    /// <param name="twoFactorSetupUrl">Host page hosting &lt;vc:two-factor-settings&gt;, linked from the view shown when the app requires two-factor and the user has none (rendered as data-two-factor-setup-url).</param>
    public async Task<IViewComponentResult> InvokeAsync(
        string? returnUrl = null,
        string proxyBaseUrl = "/api/wildwood-auth",
        bool allowRegistration = true,
        string title = "Welcome",
        string? subtitle = null,
        string externalLoginPath = "/Account/ExternalLogin",
        string? registerUrl = null,
        string? twoFactorSetupUrl = null,
        bool showPasskeySignIn = true)
    {
        AuthConfigResponse? config = null;
        try
        {
            config = await _authService.GetAuthConfigAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load auth configuration");
        }

        // Passkey sign-in: offered when the server reports passkeys enabled for the app (the same
        // rule as Blazor, React, React Native and Swift). The browser's WebAuthn support is the
        // script's to check.
        var passkeyEnabled = false;
        if (showPasskeySignIn)
        {
            try
            {
                passkeyEnabled = await _authService.IsPasskeyEnabledAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read whether passkeys are enabled");
            }
        }

        // The Passkey provider is the passkey button, never a social sign-in link.
        var externalProviders = new List<string>();
        foreach (var provider in config?.ExternalProviders ?? new List<string>())
        {
            if (!WildwoodComponents.Shared.Utilities.PasskeySignIn.IsPasskeyProvider(provider))
            {
                externalProviders.Add(provider);
            }
        }

        var model = new AuthenticationViewModel
        {
            ReturnUrl = returnUrl ?? "/",
            ProxyBaseUrl = proxyBaseUrl.TrimEnd('/'),
            AllowRegistration = allowRegistration && (config?.AllowRegistration ?? true),
            ExternalProviders = externalProviders,
            PasskeySignInEnabled = WildwoodComponents.Shared.Utilities.PasskeySignIn.ShouldShow(showPasskeySignIn, passkeyEnabled),
            EnableTwoFactor = config?.EnableTwoFactor ?? false,
            Title = title,
            Subtitle = subtitle ?? "Sign in to your account",
            ExternalLoginPath = externalLoginPath,
            RegisterUrl = string.IsNullOrWhiteSpace(registerUrl) ? null : registerUrl,
            TwoFactorSetupUrl = string.IsNullOrWhiteSpace(twoFactorSetupUrl) ? null : twoFactorSetupUrl
        };

        return View(model);
    }
}
