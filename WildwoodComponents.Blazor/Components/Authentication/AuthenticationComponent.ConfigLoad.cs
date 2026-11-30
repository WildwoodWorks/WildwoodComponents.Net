namespace WildwoodComponents.Blazor.Components.Authentication;

/// <summary>
/// Tracks the authentication-configuration load explicitly, so the login footer can tell
/// "the load has not finished" from "the load failed".
/// </summary>
/// <remarks>
/// The footer used to infer failure from <c>_authConfig == null &amp;&amp; !IsLoading</c>. On Blazor
/// Server that is also true for the render the interactive circuit produces before the fetch
/// starts: <c>BaseWildwoodComponent</c> awaits the theme service before calling
/// <c>OnComponentInitializedAsync</c>, Blazor renders at that await, and the footer flashed
/// "Unable to load authentication configuration." although the call that followed succeeded.
/// </remarks>
public partial class AuthenticationComponent
{
    /// <summary>Starts at <see cref="AuthConfigLoadState.NotStarted"/>, which renders like loading.</summary>
    private AuthConfigLoadState _authConfigLoadState = AuthConfigLoadState.NotStarted;

    /// <summary>
    /// Uses the <see cref="AuthConfig"/> parameter when supplied; otherwise fetches the
    /// configuration for <see cref="AppId"/>. A null answer is a failed load: the service returns
    /// null for a non-success status and for an exception, and <c>ExecuteAsync</c> turns a throw
    /// into null too.
    /// </summary>
    private async Task LoadAuthConfigurationAsync()
    {
        if (_authConfig != null)
        {
            _authConfigLoadState = AuthConfigLoadState.Loaded;
            return;
        }

        if (string.IsNullOrEmpty(AppId))
        {
            // Nothing to load for: there is no call, so it neither loads nor fails.
            _authConfigLoadState = AuthConfigLoadState.NotRequested;
            return;
        }

        _authConfigLoadState = AuthConfigLoadState.Loading;
        _authConfig = await ExecuteAsync(async () =>
            await AuthService.GetAuthenticationConfigurationAsync(AppId),
            "Loading authentication configuration");
        _authConfigLoadState = _authConfig != null ? AuthConfigLoadState.Loaded : AuthConfigLoadState.Failed;
    }

    /// <summary>
    /// Initialization threw before the load could settle (for example the theme service failed
    /// first), so the configuration will never arrive: report it as failed rather than leave the
    /// footer spinning.
    /// </summary>
    private void MarkAuthConfigLoadAbandoned()
    {
        if (_authConfigLoadState == AuthConfigLoadState.NotStarted || _authConfigLoadState == AuthConfigLoadState.Loading)
        {
            _authConfigLoadState = AuthConfigLoadState.Failed;
        }
    }

    /// <summary>What the login footer shows about registration, from the load state.</summary>
    private AuthFooterRegistrationState FooterRegistrationState =>
        AuthConfigFooter.Resolve(AllowRegistration, _authConfigLoadState, ShowRegistration);
}
