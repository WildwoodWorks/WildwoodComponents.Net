using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using WildwoodComponents.Shared.Models;
using WildwoodComponents.WebForms.Attribution;
using WildwoodComponents.WebForms.Logging;
using WildwoodComponents.WebForms.Models;
using WildwoodComponents.WebForms.Session;

namespace WildwoodComponents.WebForms.Services
{
    /// <summary>
    /// Calls the WildwoodAPI authentication endpoints. Endpoint paths and request shapes
    /// match the Razor package's <c>WildwoodAuthService</c> exactly.
    /// </summary>
    public sealed class WildwoodAuthService : WildwoodServiceBase, IWildwoodAuthService, IWildwoodPasskeySignInService
    {
        private readonly string _appVersion;
        private readonly WildwoodAttributionStore? _attribution;

        /// <summary>Creates the service.</summary>
        /// <param name="httpClient">The shared client.</param>
        /// <param name="sessionManager">Token storage for the current request.</param>
        /// <param name="logger">Diagnostics sink.</param>
        /// <param name="appId">The Wildwood app id.</param>
        /// <param name="appVersion">Reported to the API for diagnostics.</param>
        /// <param name="attribution">
        /// Campaign Attribution captured server-side for this visit. Optional: when present,
        /// <see cref="RegisterAsync"/> attaches its payload to a registration that carries none and
        /// drops the touches once the signup is recorded, exactly as <c>@wildwood/core</c>'s
        /// <c>register</c> does.
        /// </param>
        public WildwoodAuthService(
            HttpClient httpClient,
            IWildwoodSessionManager sessionManager,
            IWildwoodLogger? logger,
            string? appId,
            string appVersion = "1.0.0",
            WildwoodAttributionStore? attribution = null)
            : base(httpClient, sessionManager, logger, appId)
        {
            _appVersion = appVersion;
            _attribution = attribution;
        }

        /// <inheritdoc />
        public async Task<AuthResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            try
            {
                var apiRequest = new WildwoodLoginRequest
                {
                    Username = request.Username,
                    Password = request.Password,
                    AppId = AppId,
                    AppVersion = _appVersion,
                    Platform = "web",
                    DeviceInfo = "server"
                };

                using (var response = await SendAsync(HttpMethod.Post, "auth/login", apiRequest, cancellationToken).ConfigureAwait(false))
                {
                    var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                    if (response.IsSuccessStatusCode)
                    {
                        var wwResponse = Deserialize<WildwoodAuthenticateResponse>(content);
                        if (wwResponse != null)
                        {
                            var authResponse = AuthResponse.FromWildwoodResponse(wwResponse);

                            // Tokens are only good once 2FA is satisfied; storing them here
                            // would sign the user in on the strength of a password alone.
                            if (!wwResponse.RequiresTwoFactor)
                            {
                                SessionManager.SetTokens(wwResponse.JwtToken, wwResponse.RefreshToken);
                                SessionManager.SetRequiresPasswordReset(wwResponse.RequiresPasswordReset);
                                SessionManager.SetTwoFactorEnrollmentPending(authResponse.RequiresTwoFactorEnrollment);
                            }

                            return AuthResult.Success(authResponse);
                        }
                    }

                    Logger.Warn("WildwoodAPI login returned " + (int)response.StatusCode + ": " + Truncate(content));

                    var errorResponse = Deserialize<ApiErrorResponse>(content);
                    return AuthResult.Failure(
                        errorResponse?.Message ?? "Login failed",
                        errorResponse?.RequiresTwoFactor ?? false);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Error("Login request failed.", ex);
                return AuthResult.Failure("An error occurred during login. Please try again.");
            }
        }

        /// <inheritdoc />
        public async Task<AuthResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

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
                    AppId = AppId,
                    // The caller's payload wins — the browser engine's, posted through the proxy — and
                    // otherwise whatever this visit captured server-side is attached here.
                    Attribution = request.Attribution ?? ResolveCapturedAttribution()
                };

                using (var response = await SendAsync(HttpMethod.Post, "auth/register", apiRequest, cancellationToken).ConfigureAwait(false))
                {
                    var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                    if (response.IsSuccessStatusCode)
                    {
                        var wwResponse = Deserialize<WildwoodAuthenticateResponse>(content);
                        if (wwResponse != null)
                        {
                            var authResponse = AuthResponse.FromWildwoodResponse(wwResponse);
                            SessionManager.SetTokens(wwResponse.JwtToken, wwResponse.RefreshToken);
                            SessionManager.SetRequiresPasswordReset(wwResponse.RequiresPasswordReset);
                            SessionManager.SetTwoFactorEnrollmentPending(authResponse.RequiresTwoFactorEnrollment);
                            // Recorded with the account: a later signup in this session must not reuse
                            // the same touches. A failed registration keeps them.
                            ClearCapturedAttribution();
                            return AuthResult.Success(authResponse);
                        }
                    }

                    Logger.Warn("WildwoodAPI registration returned " + (int)response.StatusCode + ": " + Truncate(content));

                    var errorResponse = Deserialize<ApiErrorResponse>(content);
                    return AuthResult.Failure(errorResponse?.Message ?? "Registration failed");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Error("Registration request failed.", ex);
                return AuthResult.Failure("An error occurred during registration. Please try again.");
            }
        }

        /// <inheritdoc />
        public async Task LogoutAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                var refreshToken = SessionManager.GetRefreshToken();
                if (!string.IsNullOrEmpty(refreshToken))
                {
                    using (await SendAsync(
                               HttpMethod.Post,
                               "auth/revoke-token",
                               new WildwoodRefreshTokenRequest { RefreshToken = refreshToken! },
                               cancellationToken).ConfigureAwait(false))
                    {
                    }
                }
            }
            catch (Exception ex)
            {
                // Including cancellation: a sign-out that cannot reach the API still has to
                // drop the local tokens, or the user stays signed in on this server.
                Logger.Warn("Revoking the refresh token failed; clearing local tokens anyway.", ex);
            }
            finally
            {
                SessionManager.ClearTokens();
            }
        }

        /// <inheritdoc />
        public async Task<AuthResult> RefreshTokenAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                var refreshToken = SessionManager.GetRefreshToken();
                if (string.IsNullOrEmpty(refreshToken))
                {
                    return AuthResult.Failure("No refresh token available");
                }

                var apiRequest = new WildwoodRefreshTokenRequest { RefreshToken = refreshToken! };

                using (var response = await SendAsync(HttpMethod.Post, "auth/refresh-token", apiRequest, cancellationToken).ConfigureAwait(false))
                {
                    var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                    if (response.IsSuccessStatusCode)
                    {
                        var wwResponse = Deserialize<WildwoodAuthenticateResponse>(content);
                        if (wwResponse != null)
                        {
                            // The refresh-token endpoint never returns requiresPasswordReset, so
                            // mapping its response verbatim would clear a pending forced reset and
                            // a user who refreshed before resetting would silently stop being
                            // asked. Carry the prior flag forward (true stays true; false never
                            // becomes true), mirroring @wildwood/core authService.refreshToken.
                            if (SessionManager.RequiresPasswordReset)
                            {
                                wwResponse.RequiresPasswordReset = true;
                            }

                            var authResponse = AuthResponse.FromWildwoodResponse(wwResponse);
                            SessionManager.SetTokens(wwResponse.JwtToken, wwResponse.RefreshToken);
                            // Re-derived, not carried forward: the refreshed token's claim says
                            // whether it is still restricted, and that is how enrollment is lifted.
                            SessionManager.SetTwoFactorEnrollmentPending(authResponse.RequiresTwoFactorEnrollment);
                            return AuthResult.Success(authResponse);
                        }
                    }

                    Logger.Warn("WildwoodAPI token refresh returned " + (int)response.StatusCode + ".");
                    SessionManager.ClearTokens();
                    return AuthResult.Failure("Token refresh failed");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Error("Token refresh failed.", ex);
                SessionManager.ClearTokens();
                return AuthResult.Failure("An error occurred refreshing the session.");
            }
        }

        /// <summary>The copy JS's useAuthenticationLogic shows when the restriction is still in place.</summary>
        public const string EnrollmentStillPendingMessage =
            "Two-factor authentication is not set up yet. Add a method to continue.";

        /// <inheritdoc />
        public async Task<AuthResult> CompleteTwoFactorEnrollmentAsync(CancellationToken cancellationToken = default)
        {
            if (SessionManager.GetRefreshToken() is not { Length: > 0 })
            {
                return AuthResult.Failure("Your sign-in has expired. Please sign in again.");
            }

            var refreshed = await RefreshTokenAsync(cancellationToken).ConfigureAwait(false);
            if (!refreshed.Succeeded || refreshed.Response == null)
            {
                return AuthResult.Failure("Your sign-in has expired. Please sign in again.");
            }

            if (refreshed.Response.RequiresTwoFactorEnrollment)
            {
                return AuthResult.Failure(EnrollmentStillPendingMessage);
            }

            return refreshed;
        }

        /// <inheritdoc />
        public async Task<ApiResult> ForgotPasswordAsync(string email, CancellationToken cancellationToken = default)
        {
            try
            {
                var apiRequest = new WildwoodForgotPasswordRequest
                {
                    Email = email,
                    AppId = AppId
                };

                using (var response = await SendAsync(HttpMethod.Post, "auth/forgot-password", apiRequest, cancellationToken).ConfigureAwait(false))
                {
                    return response.IsSuccessStatusCode
                        ? ApiResult.Ok("If an account with that email exists, a reset link has been sent.")
                        : ApiResult.Fail("Failed to process password reset request.");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Error("Forgot-password request failed.", ex);
                return ApiResult.Fail("An error occurred. Please try again.");
            }
        }

        /// <inheritdoc />
        public async Task<ApiResult> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            try
            {
                var apiRequest = new WildwoodResetPasswordRequest
                {
                    NewPassword = request.NewPassword,
                    ConfirmPassword = request.ConfirmPassword,
                    AppId = AppId,
                    ResetToken = request.Token is { Length: > 0 } ? request.Token : null
                };

                // auth/reset-password is [Authorize] and identifies the user from the JWT alone,
                // so the forced reset needs the session's bearer token. An emailed reset token is
                // the one anonymous case (the JS SDK's skipAuth path).
                using (var response = await SendAsync(
                           HttpMethod.Post,
                           "auth/reset-password",
                           apiRequest,
                           apiRequest.ResetToken == null,
                           cancellationToken).ConfigureAwait(false))
                {
                    if (response.IsSuccessStatusCode)
                    {
                        SessionManager.SetRequiresPasswordReset(false);
                        return ApiResult.Ok("Password has been reset successfully.");
                    }

                    var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var errorResponse = Deserialize<ApiErrorResponse>(content);
                    return ApiResult.Fail(errorResponse?.Message ?? "Password reset failed.");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Error("Password reset failed.", ex);
                return ApiResult.Fail("An error occurred. Please try again.");
            }
        }

        /// <inheritdoc />
        public async Task<AuthResult> VerifyTwoFactorAsync(TwoFactorVerifyRequest request, CancellationToken cancellationToken = default)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            try
            {
                var apiRequest = new WildwoodTwoFactorVerifyRequest
                {
                    SessionId = request.SessionId ?? string.Empty,
                    Code = request.Code,
                    RememberDevice = request.RememberDevice
                };

                using (var response = await SendAsync(HttpMethod.Post, "twofactor/verify", apiRequest, cancellationToken).ConfigureAwait(false))
                {
                    var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                    if (response.IsSuccessStatusCode)
                    {
                        var wwResponse = Deserialize<WildwoodTwoFactorResponse>(content);
                        if (wwResponse != null && wwResponse.Success && wwResponse.AuthResponse != null)
                        {
                            var authResponse = AuthResponse.FromWildwoodResponse(wwResponse.AuthResponse);
                            SessionManager.SetTokens(
                                wwResponse.AuthResponse.JwtToken,
                                wwResponse.AuthResponse.RefreshToken);
                            SessionManager.SetRequiresPasswordReset(wwResponse.AuthResponse.RequiresPasswordReset);
                            SessionManager.SetTwoFactorEnrollmentPending(authResponse.RequiresTwoFactorEnrollment);
                            return AuthResult.Success(authResponse);
                        }

                        return AuthResult.Failure(wwResponse?.Message ?? "Two-factor verification failed");
                    }

                    var errorResponse = Deserialize<ApiErrorResponse>(content);
                    return AuthResult.Failure(errorResponse?.Message ?? "Two-factor verification failed");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Error("Two-factor verification failed.", ex);
                return AuthResult.Failure("An error occurred during verification. Please try again.");
            }
        }

        /// <inheritdoc />
        public async Task<AuthConfigResponse> GetAuthConfigAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                // Interpolated rather than concatenated so the parity checker extracts the
                // same normalised path the other stacks produce for this call.
                using (var response = await SendAsync(
                           HttpMethod.Get,
                           $"twofactor/configuration/{Uri.EscapeDataString(AppId)}",
                           null,
                           cancellationToken).ConfigureAwait(false))
                {
                    if (response.IsSuccessStatusCode)
                    {
                        var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        var config = Deserialize<AuthConfigResponse>(content);
                        if (config != null)
                        {
                            return config;
                        }
                    }
                    else
                    {
                        Logger.Warn("WildwoodAPI auth configuration returned " + (int)response.StatusCode + ".");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to read the auth configuration.", ex);
            }

            // Permissive defaults so an API outage degrades to a plain login form rather
            // than an empty page. Two-factor is off here because the login response, not
            // this configuration, decides whether a given sign-in needs a second factor.
            return new AuthConfigResponse
            {
                AllowRegistration = true,
                EnableTwoFactor = false
            };
        }

        /// <summary>
        /// What the server captured for this visit, or null when attribution is not wired up. Never
        /// throws: measurement must not cost a signup.
        /// </summary>
        private AttributionPayloadModel? ResolveCapturedAttribution()
        {
            if (_attribution == null)
            {
                return null;
            }

            try
            {
                return _attribution.GetForRegistration();
            }
            catch (Exception ex)
            {
                Logger.Warn("Reading the captured attribution failed; registering without it. " + ex.Message);
                return null;
            }
        }

        /// <summary>Drops the captured touches after a recorded signup. Never throws.</summary>
        private void ClearCapturedAttribution()
        {
            if (_attribution == null)
            {
                return;
            }

            try
            {
                _attribution.Clear();
            }
            catch (Exception ex)
            {
                Logger.Warn("Clearing the captured attribution failed. " + ex.Message);
            }
        }

        /// <summary>
        /// Deserializes a body that may be empty or may not be JSON at all — an HTML error
        /// page from a proxy, for instance — without letting that become an exception.
        /// </summary>
        private T? Deserialize<T>(string content) where T : class
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<T>(content, JsonOptions);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <inheritdoc />
        public async Task<bool> IsPasskeyEnabledAsync(CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(AppId)) return false;
            try
            {
                // Anonymous on the API, so no bearer: a stale session token must not ride along.
                using (var response = await SendAsync(
                           HttpMethod.Get,
                           $"webauthn/enabled/{Uri.EscapeDataString(AppId)}",
                           null,
                           false,
                           cancellationToken).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode) return false;
                    var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    // The API answers {"enabled": true}, not a bare boolean.
                    return WildwoodComponents.Shared.Utilities.PasskeySignIn.ParseEnabledResponse(content);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Warn("Failed to read whether passkeys are enabled: " + ex.Message);
                return false;
            }
        }

        /// <inheritdoc />
        public async Task<string?> GetPasskeyAuthenticationOptionsAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                using (var response = await SendAsync(
                           HttpMethod.Post,
                           "webauthn/authenticate/options",
                           new { AppId },
                           false,
                           cancellationToken).ConfigureAwait(false))
                {
                    var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (response.IsSuccessStatusCode) return content;

                    Logger.Warn("WildwoodAPI passkey options returned " + (int)response.StatusCode + ": " + Truncate(content));
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to get passkey authentication options.", ex);
            }
            return null;
        }

        /// <inheritdoc />
        public async Task<AuthResult> VerifyPasskeyAuthenticationAsync(
            JsonElement credential,
            string? sessionId,
            CancellationToken cancellationToken = default)
        {
            var apiRequest = WildwoodComponents.Shared.Utilities.PasskeySignIn.BuildVerifyRequest(AppId, credential, sessionId);
            if (apiRequest == null) return AuthResult.Failure("The passkey response was not recognised.");

            try
            {
                using (var response = await SendAsync(
                           HttpMethod.Post,
                           "webauthn/authenticate",
                           apiRequest,
                           false,
                           cancellationToken).ConfigureAwait(false))
                {
                    var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                    if (response.IsSuccessStatusCode)
                    {
                        var wwResponse = Deserialize<WildwoodAuthenticateResponse>(content);
                        if (wwResponse != null)
                        {
                            // The passkey answer names the user id userId, not the login answer's id.
                            if (string.IsNullOrEmpty(wwResponse.Id))
                            {
                                wwResponse.Id = WildwoodComponents.Shared.Utilities.PasskeySignIn.ReadUserId(content) ?? string.Empty;
                            }

                            var authResponse = AuthResponse.FromWildwoodResponse(wwResponse);

                            // The same storage rule as LoginAsync: tokens only once two-factor is satisfied.
                            if (!wwResponse.RequiresTwoFactor)
                            {
                                SessionManager.SetTokens(wwResponse.JwtToken, wwResponse.RefreshToken);
                                SessionManager.SetRequiresPasswordReset(wwResponse.RequiresPasswordReset);
                                SessionManager.SetTwoFactorEnrollmentPending(authResponse.RequiresTwoFactorEnrollment);
                            }

                            return AuthResult.Success(authResponse);
                        }
                    }

                    Logger.Warn("WildwoodAPI passkey sign-in returned " + (int)response.StatusCode + ": " + Truncate(content));

                    var errorResponse = Deserialize<ApiErrorResponse>(content);
                    return AuthResult.Failure(errorResponse?.Message ?? "Passkey sign-in failed");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Error("Passkey sign-in request failed.", ex);
                return AuthResult.Failure("An error occurred during passkey sign-in. Please try again.");
            }
        }

        private static string Truncate(string content)
        {
            if (content == null)
            {
                return string.Empty;
            }

            return content.Length > 512 ? content.Substring(0, 512) + "..." : content;
        }
    }
}
