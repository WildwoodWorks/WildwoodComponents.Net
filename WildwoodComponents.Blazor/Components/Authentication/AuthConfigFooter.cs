namespace WildwoodComponents.Blazor.Components.Authentication;

/// <summary>Where AuthenticationComponent's authentication-configuration load stands.</summary>
internal enum AuthConfigLoadState
{
    /// <summary>Initialization has not reached the load yet. Rendered as loading.</summary>
    NotStarted,

    /// <summary>The fetch is in flight.</summary>
    Loading,

    /// <summary>A configuration is available (fetched, or supplied through the parameter).</summary>
    Loaded,

    /// <summary>The fetch returned nothing (non-success status or exception), or initialization aborted.</summary>
    Failed,

    /// <summary>No configuration parameter and no AppId, so there was nothing to load.</summary>
    NotRequested,
}

/// <summary>The registration line of the login footer.</summary>
internal enum AuthFooterRegistrationState
{
    /// <summary>The host hid sign-up (<c>AllowRegistration = false</c>): render nothing.</summary>
    Hidden,

    /// <summary>"Loading authentication configuration..."</summary>
    Loading,

    /// <summary>"Unable to load authentication configuration."</summary>
    LoadFailed,

    /// <summary>"Don't have an account? Sign up"</summary>
    SignUp,

    /// <summary>"Registration is currently disabled for this application."</summary>
    RegistrationDisabled,
}

/// <summary>
/// Decides the login footer's registration line. Pure, so the rule can be pinned without a renderer.
/// A host that forces registration on (<c>AllowRegistration = true</c>) never waits for the
/// configuration, as before; otherwise the footer shows a spinner until the load settles and the
/// failure text only once it has actually failed.
/// </summary>
internal static class AuthConfigFooter
{
    public static AuthFooterRegistrationState Resolve(bool? allowRegistration, AuthConfigLoadState loadState, bool showRegistration)
    {
        if (allowRegistration == false)
        {
            return AuthFooterRegistrationState.Hidden;
        }

        if (allowRegistration != true)
        {
            if (loadState == AuthConfigLoadState.NotStarted || loadState == AuthConfigLoadState.Loading)
            {
                return AuthFooterRegistrationState.Loading;
            }

            if (loadState == AuthConfigLoadState.Failed || loadState == AuthConfigLoadState.NotRequested)
            {
                return AuthFooterRegistrationState.LoadFailed;
            }
        }

        return showRegistration ? AuthFooterRegistrationState.SignUp : AuthFooterRegistrationState.RegistrationDisabled;
    }
}
