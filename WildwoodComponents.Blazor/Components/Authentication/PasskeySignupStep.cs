namespace WildwoodComponents.Blazor.Components.Authentication;

/// <summary>
/// Decides whether AuthenticationComponent offers the optional "add a passkey" step after a new
/// account signs in for the first time. Kept pure so the rule can be pinned without a renderer.
/// </summary>
public static class PasskeySignupStep
{
    /// <summary>
    /// The step is offered only when every condition holds: the sign-in that just completed came
    /// from a registration in this component, the host has not opted out, the browser can create a
    /// passkey, and passkeys are enabled for the app (system, company and app layers all agree).
    /// </summary>
    /// <param name="isNewSignup">The completing sign-in came from this component's registration path.</param>
    /// <param name="offerParameter">The component's <c>OfferPasskeySetupOnSignup</c> parameter.</param>
    /// <param name="webAuthnSupported">The browser supports WebAuthn credential creation.</param>
    /// <param name="appPasskeyEnabled">The server reports passkeys enabled for the app.</param>
    public static bool ShouldOffer(bool isNewSignup, bool offerParameter, bool webAuthnSupported, bool appPasskeyEnabled)
    {
        return isNewSignup && offerParameter && webAuthnSupported && appPasskeyEnabled;
    }
}
