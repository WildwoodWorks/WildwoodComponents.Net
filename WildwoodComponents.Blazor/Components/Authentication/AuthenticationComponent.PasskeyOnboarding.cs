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
    /// <summary>
    /// Offer a newly registered user the chance to add a passkey before sign-in completes.
    /// Only shown when passkeys are enabled for the app and the browser supports them; the user
    /// can always skip. Defaults to <c>true</c>; set <c>false</c> to go straight to
    /// <see cref="OnAuthenticationSuccess"/> after registration.
    /// </summary>
    [Parameter] public bool OfferPasskeySetupOnSignup { get; set; } = true;

    /// <summary>Set by the registration path; consumed (one-shot) when sign-in completes.</summary>
    private bool _isNewSignup;

    /// <summary>
    /// The user id the registration signed in as, when known. A completing sign-in for a different
    /// user (the new user abandoned a post-registration step and someone signed in instead) is not
    /// treated as a signup.
    /// </summary>
    private string? _newSignupUserId;

    /// <summary>Marks the sign-in now in progress as coming from a registration in this component.</summary>
    private void MarkNewSignup(AuthenticationResponse response)
    {
        _isNewSignup = true;
        _newSignupUserId = string.IsNullOrEmpty(response.UserId) ? null : response.UserId;
    }

    /// <summary>Drops a pending new-signup mark without offering the step.</summary>
    private void ClearNewSignupMark()
    {
        _isNewSignup = false;
        _newSignupUserId = null;
    }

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
        var signupUserId = _newSignupUserId;
        _isNewSignup = false;
        _newSignupUserId = null;

        if (isNewSignup && signupUserId != null && !string.IsNullOrEmpty(response.UserId)
            && !string.Equals(signupUserId, response.UserId, StringComparison.Ordinal))
        {
            isNewSignup = false;
        }

        if (!isNewSignup || !OfferPasskeySetupOnSignup || !_webAuthnSupported
            || string.IsNullOrEmpty(AppId) || string.IsNullOrEmpty(response.JwtToken))
        {
            return false;
        }

        // Resolved optionally (like attribution) so hosts that register services by hand and
        // never added the passkey service keep working: the step is simply not offered.
        var passkeyManagement = ServiceProvider.GetService(typeof(IPasskeyManagementService)) as IPasskeyManagementService;
        if (passkeyManagement == null)
        {
            return false;
        }

        bool appEnabled;
        try
        {
            appEnabled = await passkeyManagement.IsEnabledAsync(AppId);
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
