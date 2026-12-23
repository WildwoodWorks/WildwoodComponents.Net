using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using WildwoodComponents.Blazor.Models;
using WildwoodComponents.Blazor.Services;

namespace WildwoodComponents.Blazor.Components.Authentication;

/// <summary>
/// "Sign in with Passkey" on the login view. The button shows when the host has not turned it off,
/// the browser supports WebAuthn, and the server reports passkeys enabled for the app. Same rule as
/// React, React Native and Swift (JS <c>shouldShowPasskeySignIn</c>).
/// </summary>
/// <remarks>
/// The enabled check used to be "the provider list names a <c>Passkey</c> provider", and it ran only
/// when the authentication configuration had a <c>DefaultProvider</c>. An app with passkeys enabled
/// and no default provider therefore never showed the button.
/// </remarks>
public partial class AuthenticationComponent
{
    /// <summary>
    /// Show "Sign in with Passkey" on the login view. It appears only when the browser supports
    /// WebAuthn and passkeys are enabled for the app. Defaults to <c>true</c>.
    /// </summary>
    [Parameter] public bool ShowPasskeySignIn { get; set; } = true;

    /// <summary>
    /// The last passkey prompt ended without a sign-in. A browser with no passkey for the site offers only
    /// phones and security keys, never the device in use, so the login view then says how to add one.
    /// </summary>
    private bool _passkeySignInUnfinished;

    /// <summary>The login view renders the passkey button.</summary>
    private bool ShowPasskeySignInButton => ShowPasskeySignIn && _passkeyEnabled && _webAuthnSupported;

    /// <summary>
    /// At least one social provider button will render. The <c>Passkey</c> provider is the passkey
    /// button, never a social one, so it does not count.
    /// </summary>
    private bool HasSocialProviderButtons
    {
        get
        {
            if (_availableProviders == null) return false;
            foreach (var provider in _availableProviders)
            {
                if (IsPasskeyProvider(provider)) continue;
                if (IsProviderAllowed(provider)) return true;
            }
            return false;
        }
    }

    private static bool IsPasskeyProvider(AuthProvider provider) =>
        string.Equals(provider.Name, "Passkey", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Asks the server whether passkeys are enabled for the app. Any failure answers false (no
    /// button). The passkey service is resolved optionally, as the post-sign-up step does, so a host
    /// that registers services by hand keeps working; without it the provider list decides.
    /// </summary>
    private async Task LoadPasskeySignInAvailabilityAsync()
    {
        _passkeyEnabled = false;
        if (!ShowPasskeySignIn || string.IsNullOrEmpty(AppId)) return;

        if (ServiceProvider.GetService(typeof(IPasskeyManagementService)) is IPasskeyManagementService passkeys)
        {
            try
            {
                _passkeyEnabled = await passkeys.IsEnabledAsync(AppId);
            }
            catch
            {
                _passkeyEnabled = false;
            }
            return;
        }

        if (_availableProviders == null) return;
        foreach (var provider in _availableProviders)
        {
            if (IsPasskeyProvider(provider))
            {
                _passkeyEnabled = true;
                return;
            }
        }
    }

    /// <summary>
    /// Signs in with a passkey: options from the server, the browser's WebAuthn prompt, verify, then
    /// the same checks a password sign-in runs (two-factor, forced reset, disclaimers, required
    /// enrollment). A passkey sign-in is never a new signup. A dismissed or
    /// timed-out prompt shows a note, not an error.
    /// </summary>
    private async Task HandlePasskeyLogin()
    {
        // The button only renders once availability is known, but the same race applies if it is
        // ever reached earlier: initialization would clear this attempt's error (Readiness.cs).
        if (!_initializationComplete) return;

        _successMessage = "";
        _passkeySignInUnfinished = false;
        ClearError();
        ClearNewSignupMark();

        await ExecuteAsync(async () =>
        {
            if (string.IsNullOrEmpty(AppId))
            {
                throw new InvalidOperationException("AppId is required for passkey authentication.");
            }

            var options = await AuthService.GetPasskeyAuthenticationOptionsAsync(AppId);

            System.Text.Json.JsonElement credential;
            try
            {
                credential = await WebAuthnScript.RunCeremonyAsync(JS, "webauthnAuthenticate", options);
            }
            catch (JSException ex) when (IsPasskeyCancellation(ex.Message))
            {
                // The user dismissed the prompt: nothing failed, so no error.
                _passkeySignInUnfinished = true;
                return;
            }
            catch (TimeoutException)
            {
                _passkeySignInUnfinished = true;
                return;
            }

            var response = await AuthService.VerifyPasskeyAuthenticationAsync(AppId, credential);
            if (await RouteSignInResponseAsync(response))
            {
                _successMessage = "Passkey authentication successful!";
            }
        }, "Authenticating with passkey");
    }

    /// <summary>
    /// webauthn.js reports a dismissed or timed-out prompt (<c>NotAllowedError</c>) as
    /// "Authentication was cancelled or timed out." and rethrows an <c>AbortError</c> as is, whose
    /// message may carry the name or only the browser's "The operation was aborted."
    /// </summary>
    internal static bool IsPasskeyCancellation(string? message) =>
        message != null
        && (message.Contains("cancelled or timed out", StringComparison.OrdinalIgnoreCase)
            || message.Contains("AbortError", StringComparison.Ordinal)
            || message.Contains("operation was aborted", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The checks every credential sign-in runs before it completes. Returns <c>true</c> when sign-in
    /// went on to <see cref="CompleteSignInAsync"/>, <c>false</c> when a step (two-factor, forced
    /// reset, disclaimers) now holds the user.
    /// </summary>
    private async Task<bool> RouteSignInResponseAsync(AuthenticationResponse response)
    {
        if (response.RequiresTwoFactor)
        {
            await EnterTwoFactorStepAsync(response);
            return false;
        }

        // A temporary password: the user must choose a new one before sign-in completes.
        if (response.RequiresPasswordReset)
        {
            _pendingAuthResponse = response;
            _showPasswordReset = true;
            _resetModel = new PasswordResetModel();

            if (!string.IsNullOrEmpty(AppId))
            {
                _passwordRequirements = await AuthService.GetPasswordRequirementsAsync(AppId);
            }

            StateHasChanged();
            return false;
        }

        if (response.RequiresDisclaimerAcceptance && response.PendingDisclaimers != null && response.PendingDisclaimers.Count > 0)
        {
            _pendingAuthResponse = response;
            _pendingDisclaimers = response.PendingDisclaimers;
            _showDisclaimers = true;
            StateHasChanged();
            return false;
        }

        await CompleteSignInAsync(response);
        return true;
    }
}
