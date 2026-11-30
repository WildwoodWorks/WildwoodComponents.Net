using WildwoodComponents.Razor.Models;

namespace WildwoodComponents.Razor.Services;

/// <summary>
/// Authentication service for communicating with WildwoodAPI auth endpoints.
/// Razor Pages equivalent of WildwoodComponents.Services.IAuthenticationService.
/// </summary>
public interface IWildwoodAuthService
{
    /// <summary>
    /// Authenticate with username and password
    /// </summary>
    Task<AuthResult> LoginAsync(LoginRequest request);

    /// <summary>
    /// Register a new user account
    /// </summary>
    Task<AuthResult> RegisterAsync(RegisterRequest request);

    /// <summary>
    /// Log out and invalidate the current session
    /// </summary>
    Task LogoutAsync();

    /// <summary>
    /// Refresh the JWT access token using the refresh token
    /// </summary>
    Task<AuthResult> RefreshTokenAsync();

    /// <summary>
    /// Request a password reset email
    /// </summary>
    Task<ApiResult> ForgotPasswordAsync(string email);

    /// <summary>
    /// Reset password with a token
    /// </summary>
    Task<ApiResult> ResetPasswordAsync(ResetPasswordRequest request);

    /// <summary>
    /// Verify a two-factor authentication code
    /// </summary>
    Task<AuthResult> VerifyTwoFactorAsync(TwoFactorVerifyRequest request);

    /// <summary>
    /// Get the authentication configuration for the current app (social providers, registration settings, etc.)
    /// </summary>
    Task<AuthConfigResponse?> GetAuthConfigAsync();

    /// <summary>
    /// Call once the user has enrolled a two-factor method after a sign-in that answered
    /// <see cref="AuthResponse.RequiresTwoFactorEnrollment"/>. Refreshes the held session so the
    /// restricted token is replaced; succeeds only when the new one is no longer restricted, and
    /// then the proxy finishes the app sign-in it withheld. Port of JS
    /// <c>session.completeTwoFactorEnrollment()</c>. Defaults to a failure so existing
    /// implementations keep compiling.
    /// </summary>
    Task<AuthResult> CompleteTwoFactorEnrollmentAsync()
        => Task.FromResult(AuthResult.Failure("Two-factor enrollment completion is not supported."));

    /// <summary>
    /// Whether the server reports passkeys enabled for the app (an anonymous call). Any failure
    /// answers <c>false</c>, so the login view hides a button that could not work. Defaults to
    /// <c>false</c> so existing implementations keep compiling.
    /// </summary>
    Task<bool> IsPasskeyEnabledAsync() => Task.FromResult(false);

    /// <summary>
    /// The WebAuthn authentication options for a passkey sign-in, as the raw JSON the API
    /// returned (the proxy hands it to the browser unchanged), or <c>null</c> when they could not
    /// be fetched.
    /// </summary>
    Task<string?> GetPasskeyAuthenticationOptionsAsync() => Task.FromResult<string?>(null);

    /// <summary>
    /// Verifies the browser's passkey assertion and, on success, stores the tokens exactly as
    /// <see cref="LoginAsync"/> does, so the proxy finishes the sign-in the same way (including a
    /// two-factor challenge, a forced reset or required enrollment).
    /// </summary>
    /// <param name="credential">The assertion the browser produced.</param>
    /// <param name="sessionId">The challenge session from the options the browser was given.</param>
    Task<AuthResult> VerifyPasskeyAuthenticationAsync(System.Text.Json.JsonElement credential, string? sessionId)
        => Task.FromResult(AuthResult.Failure("Passkey sign-in is not supported."));
}
