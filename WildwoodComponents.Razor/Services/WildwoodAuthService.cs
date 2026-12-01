using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WildwoodComponents.Shared.Models;
using WildwoodComponents.Razor.Models;

namespace WildwoodComponents.Razor.Services;

/// <summary>
/// Authentication service implementation that calls WildwoodAPI auth endpoints.
/// Razor Pages equivalent of WildwoodComponents.Services.AuthenticationService.
/// </summary>
public class WildwoodAuthService : IWildwoodAuthService
{
    private readonly HttpClient _httpClient;
    private readonly IWildwoodSessionManager _sessionManager;
    private readonly ILogger<WildwoodAuthService> _logger;
    private readonly string _appId;
    private readonly string _appVersion;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public WildwoodAuthService(
        HttpClient httpClient,
        IWildwoodSessionManager sessionManager,
        ILogger<WildwoodAuthService> logger,
        string appId,
        string appVersion = "1.0.0")
    {
        _httpClient = httpClient;
        _sessionManager = sessionManager;
        _logger = logger;
        _appId = appId;
        _appVersion = appVersion;
    }

    public async Task<AuthResult> LoginAsync(LoginRequest request)
    {
        try
        {
            var apiRequest = new WildwoodLoginRequest
            {
                Username = request.Username,
                Password = request.Password,
                AppId = _appId,
                AppVersion = _appVersion,
                Platform = "web",
                DeviceInfo = "server"
            };

            using var response = await _httpClient.PostAsJsonAsync("auth/login", apiRequest);
            var content = await response.Content.ReadAsStringAsync();

            if (response.IsSuccessStatusCode)
            {
                var wwResponse = JsonSerializer.Deserialize<WildwoodAuthenticateResponse>(content, JsonOptions);
                if (wwResponse != null)
                {
                    var authResponse = AuthResponse.FromWildwoodResponse(wwResponse);

                    if (!wwResponse.RequiresTwoFactor)
                    {
                        _sessionManager.SetTokens(wwResponse.JwtToken, wwResponse.RefreshToken);
                        _sessionManager.SetRequiresPasswordReset(wwResponse.RequiresPasswordReset);
                        _sessionManager.SetTwoFactorEnrollmentPending(authResponse.RequiresTwoFactorEnrollment);
                    }

                    return AuthResult.Success(authResponse);
                }
            }

            _logger.LogWarning("WildwoodAPI login returned {StatusCode}: {Content}",
                (int)response.StatusCode, content);

            var errorResponse = JsonSerializer.Deserialize<ApiErrorResponse>(content, JsonOptions);
            return AuthResult.Failure(
                errorResponse?.Message ?? "Login failed",
                errorResponse?.RequiresTwoFactor ?? false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Login request failed");
            return AuthResult.Failure("An error occurred during login. Please try again.");
        }
    }

    public async Task<AuthResult> RegisterAsync(RegisterRequest request)
    {
        try
        {
            var apiRequest = new WildwoodRegisterRequest
            {
                Email = request.Email,
                Username = request.Username,
                Password = request.Password,
                ConfirmPassword = request.ConfirmPassword,
                FirstName = request.FirstName ?? string.Empty,
                LastName = request.LastName ?? string.Empty,
                AppId = _appId,
                Attribution = request.Attribution
            };

            using var response = await _httpClient.PostAsJsonAsync("auth/register", apiRequest);
            var content = await response.Content.ReadAsStringAsync();

            if (response.IsSuccessStatusCode)
            {
                var wwResponse = JsonSerializer.Deserialize<WildwoodAuthenticateResponse>(content, JsonOptions);
                if (wwResponse != null)
                {
                    var authResponse = AuthResponse.FromWildwoodResponse(wwResponse);
                    _sessionManager.SetTokens(wwResponse.JwtToken, wwResponse.RefreshToken);
                    _sessionManager.SetRequiresPasswordReset(wwResponse.RequiresPasswordReset);
                    _sessionManager.SetTwoFactorEnrollmentPending(authResponse.RequiresTwoFactorEnrollment);
                    return AuthResult.Success(authResponse);
                }
            }

            var errorResponse = JsonSerializer.Deserialize<ApiErrorResponse>(content, JsonOptions);
            return AuthResult.Failure(errorResponse?.Message ?? "Registration failed");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Registration request failed");
            return AuthResult.Failure("An error occurred during registration. Please try again.");
        }
    }

    public async Task LogoutAsync()
    {
        try
        {
            var refreshToken = _sessionManager.GetRefreshToken();
            if (!string.IsNullOrEmpty(refreshToken))
            {
                _sessionManager.ApplyAuthorizationHeader(_httpClient);
                await _httpClient.PostAsJsonAsync("auth/revoke-token", new { RefreshToken = refreshToken });
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Revoke token API call failed, clearing local tokens anyway");
        }
        finally
        {
            _sessionManager.ClearTokens();
        }
    }

    public async Task<AuthResult> RefreshTokenAsync()
    {
        try
        {
            var refreshToken = _sessionManager.GetRefreshToken();
            if (string.IsNullOrEmpty(refreshToken))
                return AuthResult.Failure("No refresh token available");

            var apiRequest = new WildwoodRefreshTokenRequest { RefreshToken = refreshToken };
            using var response = await _httpClient.PostAsJsonAsync("auth/refresh-token", apiRequest);
            var content = await response.Content.ReadAsStringAsync();

            if (response.IsSuccessStatusCode)
            {
                var wwResponse = JsonSerializer.Deserialize<WildwoodAuthenticateResponse>(content, JsonOptions);
                if (wwResponse != null)
                {
                    // The refresh-token endpoint never returns requiresPasswordReset, so mapping
                    // its response verbatim would clear a pending forced reset and a user who
                    // refreshed before resetting would silently stop being asked. Carry the prior
                    // flag forward (true stays true; false never becomes true), mirroring
                    // @wildwood/core authService.refreshToken.
                    if (_sessionManager.RequiresPasswordReset)
                    {
                        wwResponse.RequiresPasswordReset = true;
                    }

                    var authResponse = AuthResponse.FromWildwoodResponse(wwResponse);
                    _sessionManager.SetTokens(wwResponse.JwtToken, wwResponse.RefreshToken);
                    // Re-derived, not carried forward: the refreshed token's claim says whether it
                    // is still restricted, and that is how enrollment gets lifted.
                    _sessionManager.SetTwoFactorEnrollmentPending(authResponse.RequiresTwoFactorEnrollment);
                    return AuthResult.Success(authResponse);
                }
            }

            _sessionManager.ClearTokens();
            return AuthResult.Failure("Token refresh failed");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Token refresh failed");
            _sessionManager.ClearTokens();
            return AuthResult.Failure("An error occurred refreshing the session.");
        }
    }

    /// <summary>The copy JS's useAuthenticationLogic shows when the restriction is still in place.</summary>
    public const string EnrollmentStillPendingMessage =
        "Two-factor authentication is not set up yet. Add a method to continue.";

    public async Task<AuthResult> CompleteTwoFactorEnrollmentAsync()
    {
        if (string.IsNullOrEmpty(_sessionManager.GetRefreshToken()))
            return AuthResult.Failure("Your sign-in has expired. Please sign in again.");

        var refreshed = await RefreshTokenAsync();
        if (!refreshed.Succeeded || refreshed.Response == null)
            return AuthResult.Failure("Your sign-in has expired. Please sign in again.");

        if (refreshed.Response.RequiresTwoFactorEnrollment)
            return AuthResult.Failure(EnrollmentStillPendingMessage);

        return refreshed;
    }

    public async Task<ApiResult> ForgotPasswordAsync(string email)
    {
        try
        {
            var apiRequest = new WildwoodForgotPasswordRequest
            {
                Email = email,
                AppId = _appId
            };

            using var response = await _httpClient.PostAsJsonAsync("auth/forgot-password", apiRequest);
            return response.IsSuccessStatusCode
                ? ApiResult.Ok("If an account with that email exists, a reset link has been sent.")
                : ApiResult.Fail("Failed to process password reset request.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Forgot password request failed");
            return ApiResult.Fail("An error occurred. Please try again.");
        }
    }

    public async Task<ApiResult> ResetPasswordAsync(ResetPasswordRequest request)
    {
        try
        {
            var apiRequest = new WildwoodResetPasswordRequest
            {
                NewPassword = request.NewPassword,
                ConfirmPassword = request.ConfirmPassword,
                AppId = _appId,
                ResetToken = string.IsNullOrEmpty(request.Token) ? null : request.Token
            };

            // auth/reset-password is [Authorize] on the API and identifies the user from the JWT
            // alone — the body carries no email or user id. Without the session's bearer token
            // this always 401s. An emailed reset token is the one anonymous case (the JS SDK's
            // skipAuth path), so the header is applied only when no token was supplied.
            if (apiRequest.ResetToken is null)
            {
                _sessionManager.ApplyAuthorizationHeader(_httpClient);
            }

            using var response = await _httpClient.PostAsJsonAsync("auth/reset-password", apiRequest);
            var content = await response.Content.ReadAsStringAsync();

            if (response.IsSuccessStatusCode)
            {
                _sessionManager.SetRequiresPasswordReset(false);
                return ApiResult.Ok("Password has been reset successfully.");
            }

            var errorResponse = JsonSerializer.Deserialize<ApiErrorResponse>(content, JsonOptions);
            return ApiResult.Fail(errorResponse?.Message ?? "Password reset failed.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Password reset failed");
            return ApiResult.Fail("An error occurred. Please try again.");
        }
    }

    public async Task<AuthResult> VerifyTwoFactorAsync(TwoFactorVerifyRequest request)
    {
        try
        {
            var apiRequest = new WildwoodTwoFactorVerifyRequest
            {
                SessionId = request.SessionId ?? string.Empty,
                Code = request.Code,
                RememberDevice = request.RememberDevice
            };

            using var response = await _httpClient.PostAsJsonAsync("twofactor/verify", apiRequest);
            var content = await response.Content.ReadAsStringAsync();

            if (response.IsSuccessStatusCode)
            {
                var wwResponse = JsonSerializer.Deserialize<WildwoodTwoFactorResponse>(content, JsonOptions);
                if (wwResponse?.Success == true && wwResponse.AuthResponse != null)
                {
                    var authResponse = AuthResponse.FromWildwoodResponse(wwResponse.AuthResponse);
                    _sessionManager.SetTokens(
                        wwResponse.AuthResponse.JwtToken,
                        wwResponse.AuthResponse.RefreshToken);
                    _sessionManager.SetRequiresPasswordReset(wwResponse.AuthResponse.RequiresPasswordReset);
                    _sessionManager.SetTwoFactorEnrollmentPending(authResponse.RequiresTwoFactorEnrollment);
                    return AuthResult.Success(authResponse);
                }

                return AuthResult.Failure(wwResponse?.Message ?? "Two-factor verification failed");
            }

            var errorResponse = JsonSerializer.Deserialize<ApiErrorResponse>(content, JsonOptions);
            return AuthResult.Failure(errorResponse?.Message ?? "Two-factor verification failed");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Two-factor verification failed");
            return AuthResult.Failure("An error occurred during verification. Please try again.");
        }
    }

    public async Task<AuthConfigResponse?> GetAuthConfigAsync()
    {
        try
        {
            using var response = await _httpClient.GetAsync($"twofactor/configuration/{_appId}");
            if (response.IsSuccessStatusCode)
            {
                var content = await response.Content.ReadAsStringAsync();
                return JsonSerializer.Deserialize<AuthConfigResponse>(content, JsonOptions);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get auth configuration");
        }

        // Return defaults if API is unavailable
        return new AuthConfigResponse
        {
            AllowRegistration = true,
            EnableTwoFactor = false
        };
    }

    public async Task<bool> IsPasskeyEnabledAsync()
    {
        if (string.IsNullOrEmpty(_appId)) return false;
        try
        {
            using var response = await _httpClient.GetAsync($"webauthn/enabled/{Uri.EscapeDataString(_appId)}");
            if (!response.IsSuccessStatusCode) return false;
            var content = await response.Content.ReadAsStringAsync();
            // The API answers {"enabled": true}, not a bare boolean.
            return Shared.Utilities.PasskeySignIn.ParseEnabledResponse(content);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read whether passkeys are enabled");
            return false;
        }
    }

    public async Task<string?> GetPasskeyAuthenticationOptionsAsync()
    {
        try
        {
            using var response = await _httpClient.PostAsJsonAsync("webauthn/authenticate/options", new { AppId = _appId });
            var content = await response.Content.ReadAsStringAsync();
            if (response.IsSuccessStatusCode) return content;

            _logger.LogWarning("WildwoodAPI passkey options returned {StatusCode}: {Content}",
                (int)response.StatusCode, content);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get passkey authentication options");
        }
        return null;
    }

    public async Task<AuthResult> VerifyPasskeyAuthenticationAsync(JsonElement credential, string? sessionId)
    {
        var apiRequest = Shared.Utilities.PasskeySignIn.BuildVerifyRequest(_appId, credential, sessionId);
        if (apiRequest == null) return AuthResult.Failure("The passkey response was not recognised.");

        try
        {
            using var response = await _httpClient.PostAsJsonAsync("webauthn/authenticate", apiRequest);
            var content = await response.Content.ReadAsStringAsync();

            if (response.IsSuccessStatusCode)
            {
                var wwResponse = JsonSerializer.Deserialize<WildwoodAuthenticateResponse>(content, JsonOptions);
                if (wwResponse != null)
                {
                    // The passkey answer names the user id userId, not the login answer's id.
                    if (string.IsNullOrEmpty(wwResponse.Id))
                    {
                        wwResponse.Id = Shared.Utilities.PasskeySignIn.ReadUserId(content) ?? string.Empty;
                    }

                    var authResponse = AuthResponse.FromWildwoodResponse(wwResponse);

                    // The same storage rule as LoginAsync: tokens only once two-factor is satisfied.
                    if (!wwResponse.RequiresTwoFactor)
                    {
                        _sessionManager.SetTokens(wwResponse.JwtToken, wwResponse.RefreshToken);
                        _sessionManager.SetRequiresPasswordReset(wwResponse.RequiresPasswordReset);
                        _sessionManager.SetTwoFactorEnrollmentPending(authResponse.RequiresTwoFactorEnrollment);
                    }

                    return AuthResult.Success(authResponse);
                }
            }

            _logger.LogWarning("WildwoodAPI passkey sign-in returned {StatusCode}: {Content}",
                (int)response.StatusCode, content);

            var errorResponse = JsonSerializer.Deserialize<ApiErrorResponse>(content, JsonOptions);
            return AuthResult.Failure(errorResponse?.Message ?? "Passkey sign-in failed");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Passkey sign-in request failed");
            return AuthResult.Failure("An error occurred during passkey sign-in. Please try again.");
        }
    }
}
