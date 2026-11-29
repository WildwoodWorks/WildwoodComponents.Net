using Microsoft.AspNetCore.Components;
using WildwoodComponents.Blazor.Models;
using WildwoodComponents.Blazor.Services;

namespace WildwoodComponents.Blazor.Components.Authentication;

/// <summary>
/// The optional passkey step a new user sees after registering, before
/// <see cref="OnAuthenticationSuccess"/> is raised. It runs after any required two-factor
/// enrollment, because a token still restricted by that enrollment cannot reach the passkey API.
/// </summary>
public partial class AuthenticationComponent
{
    [Inject] private IPasskeyManagementService PasskeyManagement { get; set; } = default!;

    /// <summary>
    /// Offer a newly registered user the chance to add a passkey before sign-in completes.
    /// Only shown when passkeys are enabled for the app and the browser supports them; the user
    /// can always skip. Defaults to <c>true</c>; set <c>false</c> to go straight to
    /// <see cref="OnAuthenticationSuccess"/> after registration.
    /// </summary>
    [Parameter] public bool OfferPasskeySetupOnSignup { get; set; } = true;

    /// <summary>Set by the registration path; consumed (one-shot) when sign-in completes.</summary>
    private bool _isNewSignup;

    private bool _showPasskeyOnboarding;
    private AuthenticationResponse? _passkeyOnboardingResponse;
    private bool _passkeyAdded;

    /// <summary>
    /// Shows the passkey step when <see cref="PasskeySignupStep.ShouldOffer"/> allows it.
    /// Returns <c>true</c> when the step is now showing and sign-in completion must wait for it.
    /// Any failure to determine eligibility skips the step so sign-in is never blocked.
    /// </summary>
    private async Task<bool> TryOfferPasskeySetupAsync(AuthenticationResponse response)
    {
        var isNewSignup = _isNewSignup;
        _isNewSignup = false;

        if (!isNewSignup || !OfferPasskeySetupOnSignup || !_webAuthnSupported
            || string.IsNullOrEmpty(AppId) || string.IsNullOrEmpty(response.JwtToken))
        {
            return false;
        }

        bool appEnabled;
        try
        {
            appEnabled = await PasskeyManagement.IsEnabledAsync(AppId);
        }
        catch
        {
            appEnabled = false;
        }

        if (!PasskeySignupStep.ShouldOffer(isNewSignup, OfferPasskeySetupOnSignup, _webAuthnSupported, appEnabled))
        {
            return false;
        }

        _passkeyOnboardingResponse = response;
        _passkeyAdded = false;
        _showPasskeyOnboarding = true;
        StateHasChanged();
        return true;
    }

    /// <summary>The embedded passkey manager added, renamed or removed a passkey.</summary>
    private void HandlePasskeyOnboardingChanged()
    {
        _passkeyAdded = true;
        StateHasChanged();
    }

    /// <summary>Continue or skip: leave the step and finish signing in with the held response.</summary>
    private async Task FinishPasskeyOnboardingAsync()
    {
        var response = _passkeyOnboardingResponse;
        _showPasskeyOnboarding = false;
        _passkeyOnboardingResponse = null;
        _passkeyAdded = false;

        if (response != null)
        {
            await OnAuthenticationSuccess.InvokeAsync(response);
        }
    }
}
