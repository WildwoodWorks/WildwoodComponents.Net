using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using WildwoodComponents.Blazor.Models;
using WildwoodComponents.Shared.Utilities;

namespace WildwoodComponents.Blazor.Services
{
    // Enum to match the server AssignedRole enum
    [JsonConverter(typeof(JsonStringEnumConverter))]
    internal enum AssignedRole
    {
        ClientAdmin = 1,
        User = 2
    }

    // Simple internal DTO to match the API response structure
    internal class RegistrationResponseDto
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }
        
        [JsonPropertyName("message")]
        public string Message { get; set; } = string.Empty;
        
        [JsonPropertyName("userId")]
        public string? UserId { get; set; }
        
        [JsonPropertyName("companyClientId")]
        public string? CompanyClientId { get; set; }
        
        [JsonPropertyName("assignedRole")]
        public AssignedRole? AssignedRole { get; set; }
        
        [JsonPropertyName("grantedApps")]
        public string[]? GrantedApps { get; set; }
        
        [JsonPropertyName("requiresStripeSetup")]
        public bool RequiresStripeSetup { get; set; }
        
        [JsonPropertyName("errorCode")]
        public string? ErrorCode { get; set; }
    }

    /// <summary>
    /// Standard API error response format
    /// </summary>
    public class ApiErrorResponse
    {
        [JsonPropertyName("error")]
        public string? Error { get; set; }

        [JsonPropertyName("message")]
        public string? Message { get; set; }

        [JsonPropertyName("errorCode")]
        public string? ErrorCode { get; set; }
    }

    public interface IAuthenticationService
    {
        Task<AuthenticationResponse> LoginAsync(LoginRequest request);
        Task<AuthenticationResponse> RegisterAsync(RegistrationRequest request);
        Task<AuthenticationResponse> RegisterWithTokenAsync(RegistrationRequest request);
        Task<AuthenticationResponse> AuthenticateWithProviderAsync(string providerName, string appId);
        Task<string?> GetOAuthAuthorizeUrlAsync(string providerName, string appId);
        Task<List<AuthProvider>> GetAvailableProvidersAsync();
        Task<List<AuthProvider>> GetAvailableProvidersAsync(string appId);
        Task<CaptchaConfiguration?> GetCaptchaConfigurationAsync(string appId);
        Task<AuthenticationConfiguration?> GetAuthenticationConfigurationAsync(string appId);
        Task<bool> ValidateLicenseTokenAsync(string token);
        Task<(bool IsValid, string ErrorMessage)> ValidatePasswordAsync(string password, string appId);
        Task<string> GetPasswordRequirementsAsync(string appId);
        Task<bool> HasRegistrationTokensAsync(string appId);
        Task<bool> ValidateRegistrationTokenAsync(string token);

        /// <summary>
        /// What a registration token grants (tier, pricing, packs and features per app), from
        /// <c>GET api/registrationtokens/validate-detailed/{token}</c> with an optional
        /// <c>?appId=</c> scope. Returns <c>null</c> when the details cannot be READ — an older
        /// server without the route, or a transport failure — which is NOT the same as an invalid
        /// token: callers fall back to <see cref="ValidateRegistrationTokenAsync"/> instead of
        /// telling the registrant their token is bad. An invalid token comes back as details with
        /// <c>IsValid=false</c> and the server's message.
        /// </summary>
        Task<WildwoodComponents.Shared.Models.RegistrationTokenDetails?> GetRegistrationTokenDetailsAsync(string token, string? appId = null);

        /// <summary>
        /// Completes a password reset. The forced (temporary-password) flow leaves
        /// <paramref name="resetToken"/> null and is authenticated with the stored bearer
        /// token; supplying a token instead sends the request anonymously, matching the JS
        /// SDK's <c>skipAuth</c> emailed-link path. See
        /// <see cref="WildwoodResetPasswordRequest.ResetToken"/> — the API does not bind that
        /// field yet, so the anonymous form is wire parity only.
        /// </summary>
        Task<bool> ResetPasswordAsync(string newPassword, string confirmPassword, string appId, string? resetToken = null);
        Task<bool> RequestPasswordResetAsync(string email, string appId);
        Task LogoutAsync();
        Task<bool> RefreshTokenAsync();
        event Action<AuthenticationResponse>? OnAuthenticationChanged;
        event Action? OnLogout;

        /// <summary>
        /// Queues a Campaign Attribution claim for the next authentication change that carries a token,
        /// i.e. once a session exists. <see cref="LoginAsync"/> calls this for a provider sign-in, which
        /// has no registration request to carry the captured campaign tags; two-factor, a forced password
        /// reset or pending disclaimers can defer the session, and a claim sent before it exists would
        /// 401. A sign-out drops the queued claim and it lapses after fifteen minutes. Mirrors
        /// <c>@wildwood/core</c> <c>authService.queueAttributionClaim</c>.
        /// </summary>
        /// <param name="appId">The app the user is signing in to. An empty value queues nothing.</param>
        void QueueAttributionClaim(string? appId);

        // Passkey/WebAuthn methods
        Task<object> GetPasskeyAuthenticationOptionsAsync(string appId);
        Task<AuthenticationResponse> VerifyPasskeyAuthenticationAsync(string appId, System.Text.Json.JsonElement credential);

        /// <summary>
        /// Verifies a passkey assertion against an explicitly named challenge session (the options'
        /// <c>sessionId</c>), for a host that ran the options call itself. Null falls back to the
        /// challenge found in the credential's client data, as the two-argument form does.
        /// JS <c>verifyPasskeyAuthentication(appId, credential, sessionId?)</c>.
        /// The default body (for a host's own implementation of this interface) ignores
        /// <paramref name="sessionId"/> and uses the remembered challenge; the shipped
        /// <c>AuthenticationService</c> honours it.
        /// </summary>
        Task<AuthenticationResponse> VerifyPasskeyAuthenticationAsync(
            string appId, System.Text.Json.JsonElement credential, string? sessionId)
            => VerifyPasskeyAuthenticationAsync(appId, credential);
        Task<object> GetPasskeyRegistrationOptionsAsync(string appId);
        Task CompletePasskeyRegistrationAsync(string appId, System.Text.Json.JsonElement credential);

        // Two-Factor Authentication methods
        /// <summary>
        /// Sends a 2FA verification code (for email-based 2FA)
        /// </summary>
        Task<TwoFactorSendCodeResponse> SendTwoFactorCodeAsync(string sessionId);

        /// <summary>
        /// Verifies a 2FA code and completes authentication
        /// </summary>
        Task<TwoFactorVerifyResponse> VerifyTwoFactorCodeAsync(TwoFactorVerifyRequest request);

        /// <summary>
        /// Verifies a 2FA recovery code
        /// </summary>
        Task<TwoFactorVerifyResponse> VerifyTwoFactorRecoveryCodeAsync(string sessionId, string recoveryCode, string ipAddress);
    }

    /// <summary>
    /// Response from the OAuth authorize URL endpoint.
    /// </summary>
    internal class OAuthAuthorizeResponse
    {
        [JsonPropertyName("authorizationUrl")]
        public string? AuthorizationUrl { get; set; }
    }

    public class AuthenticationService : IAuthenticationService
    {
        /// <summary>
        /// How long a queued attribution claim stays valid, matching <c>@wildwood/core</c>'s
        /// <c>ATTRIBUTION_CLAIM_WINDOW_MS</c> and the server's claim window.
        /// </summary>
        private static readonly TimeSpan AttributionClaimWindow = TimeSpan.FromMinutes(15);

        private readonly HttpClient _httpClient;
        // Passkey challenge sessions, keyed by challenge. The signed clientDataJSON carries the challenge back,
        // so each assertion finds its own session even when one service handles concurrent sign-ins.
        private readonly PasskeyChallengeSessions _passkeySessions = new();
        private readonly ILocalStorageService _localStorage;
        private readonly ILogger<AuthenticationService> _logger;

        // WildwoodAPI answers in camelCase ({ "message": ... }). Without case-insensitive matching the
        // server's message never binds, and the user sees "Login failed with status Unauthorized"
        // instead of what actually went wrong (e.g. an expired temporary password). The same holds
        // for success bodies read by hand: a token registration's AuthenticationResponse bound only
        // the attributed JwtToken, leaving RefreshToken, UserId, Roles and the rest empty.
        private static readonly JsonSerializerOptions CaseInsensitiveJsonOptions = new() { PropertyNameCaseInsensitive = true };

        /// <summary>
        /// The Campaign Attribution engine, when the host registered one. Optional so a host that builds
        /// this service by hand keeps working; every use is best-effort and never breaks a signup.
        /// </summary>
        private readonly IAttributionService? _attribution;

        /// <summary>The claim waiting for a signed-in session, with the moment it was queued.</summary>
        private (string AppId, DateTimeOffset QueuedAt)? _queuedAttributionClaim;

        public event Action<AuthenticationResponse>? OnAuthenticationChanged;
        public event Action? OnLogout;

        public AuthenticationService(
            HttpClient httpClient,
            ILocalStorageService localStorage,
            ILogger<AuthenticationService> logger,
            IAttributionService? attribution = null)
        {
            _httpClient = httpClient;
            _localStorage = localStorage;
            _logger = logger;
            _attribution = attribution;
        }

        #region Campaign Attribution

        /// <inheritdoc />
        public void QueueAttributionClaim(string? appId)
        {
            _queuedAttributionClaim = string.IsNullOrWhiteSpace(appId)
                ? null
                : (appId!, DateTimeOffset.UtcNow);
        }

        /// <summary>
        /// The caller's payload when there is one, otherwise the engine's captured payload. Mirrors
        /// <c>@wildwood/core</c>'s <c>resolveAttribution</c>: an explicit value always wins, so a
        /// component that attaches the payload itself is not double-resolved here.
        /// </summary>
        private async Task<WildwoodComponents.Shared.Models.AttributionPayloadModel?> ResolveAttributionAsync(
            WildwoodComponents.Shared.Models.AttributionPayloadModel? explicitPayload)
        {
            if (explicitPayload is not null || _attribution is null)
            {
                return explicitPayload;
            }

            try
            {
                return await _attribution.GetForRegistrationAsync();
            }
            catch (Exception ex)
            {
                // Attribution is measurement: a failure here must never cost a signup.
                _logger.LogDebug(ex, "Reading the captured attribution payload failed; registering without it");
                return null;
            }
        }

        /// <summary>Drops the captured touches after a recorded signup. Never throws.</summary>
        private async Task ClearAttributionAsync()
        {
            if (_attribution is null)
            {
                return;
            }

            try
            {
                await _attribution.ClearAsync();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Clearing the captured attribution failed");
            }
        }

        /// <summary>
        /// Announces an authentication change and then sends a queued attribution claim if the change
        /// carries a session. This is the .NET stand-in for the <c>authChanged</c> event
        /// <c>@wildwood/core</c> subscribes the queued claim to.
        /// </summary>
        private async Task RaiseAuthenticationChangedAsync(AuthenticationResponse response)
        {
            OnAuthenticationChanged?.Invoke(response);
            await SendQueuedAttributionClaimAsync(response);
        }

        /// <summary>
        /// Sends the queued claim once a session exists. A token-less response (two-factor still pending)
        /// keeps waiting; a claim older than <see cref="AttributionClaimWindow"/> lapses; and a claim is
        /// sent at most once per queue. Failures are swallowed by
        /// <see cref="AttributionServiceExtensions.ClaimAsync"/>.
        /// </summary>
        private async Task SendQueuedAttributionClaimAsync(AuthenticationResponse? response)
        {
            var queued = _queuedAttributionClaim;
            if (queued is null)
            {
                return;
            }

            // Not a signed-in session yet (two-factor, or a registration that returned no tokens): keep waiting.
            if (response is null || string.IsNullOrEmpty(response.JwtToken))
            {
                return;
            }

            _queuedAttributionClaim = null;

            if (_attribution is null || DateTimeOffset.UtcNow - queued.Value.QueuedAt > AttributionClaimWindow)
            {
                return;
            }

            await _attribution.ClaimAsync(_httpClient, queued.Value.AppId, response.JwtToken);
        }

        #endregion

        public async Task<AuthenticationResponse> LoginAsync(LoginRequest request)
        {
            try
            {
                // Note: Login typically doesn't validate password complexity 
                // since existing users may have passwords that predate current requirements
                
                // Map LoginRequest to AuthenticateRequest (server expects PascalCase)
                _logger.LogDebug("LoginAsync - Request details: Username='{Username}', AppId='{AppId}', Platform='{Platform}'", 
                    request.Username, request.AppId ?? "NULL", request.Platform ?? "NULL");
                
                var loginDto = new
                {
                    Username = request.Username,  // Primary login identifier
                    Email = request.Email,        // Optional, for backward compatibility
                    Password = request.Password,
                    AppId = request.AppId,
                    Platform = request.Platform,
                    DeviceInfo = request.DeviceInfo,
                    ProviderName = request.ProviderName,
                    ProviderToken = request.ProviderToken,
                    TrustedDeviceToken = request.TrustedDeviceToken, // For 2FA trusted device bypass
                    AppVersion = request.AppVersion ?? "1.0.0"
                };
                
                var response = await _httpClient.PostAsJsonAsync("api/auth/login", loginDto);

                if (response.IsSuccessStatusCode)
                {
                    var authResponse = await response.Content.ReadFromJsonAsync<AuthenticationResponse>();
                    if (authResponse != null)
                    {
                        // A provider sign-in may have just created the account, and a provider signup has no
                        // registration request to carry the campaign touches. Queue a claim: it goes out on the
                        // next signed-in authentication change, which is the one below or, when two-factor
                        // defers the session, the one verification makes.
                        if (!string.IsNullOrWhiteSpace(request.ProviderToken))
                        {
                            QueueAttributionClaim(request.AppId);
                        }

                        // If 2FA is required, don't store auth yet - return for UI to handle
                        if (authResponse.RequiresTwoFactor)
                        {
                            _logger.LogInformation("Login requires 2FA verification for user: {Username}", request.Username);
                            return authResponse;
                        }

                        await StoreAuthenticationAsync(authResponse);
                        await RaiseAuthenticationChangedAsync(authResponse);
                        return authResponse;
                    }
                }

                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError("Login failed with status {StatusCode}. Error content: {ErrorContent}", response.StatusCode, errorContent);

                try
                {
                    var errorResponse = JsonSerializer.Deserialize<ErrorResponse>(errorContent, CaseInsensitiveJsonOptions);
                    throw new AuthenticationException(errorResponse?.Message ?? $"Login failed with status {response.StatusCode}");
                }
                catch (JsonException)
                {
                    // If we can't parse the error response, use the raw content
                    throw new AuthenticationException($"Login failed with status {response.StatusCode}: {errorContent}");
                }
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "Network error during login");
                throw new AuthenticationException("Network error. Please check your connection and try again.");
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Error parsing login response");
                throw new AuthenticationException("Invalid response from server");
            }
        }

        public async Task<AuthenticationResponse> RegisterAsync(RegistrationRequest request)
        {
            try
            {
                // Validate password requirements before sending to API
                if (!string.IsNullOrEmpty(request.Password))
                {
                    var authConfig = await GetAuthenticationConfigurationAsync(request.AppId);
                    if (authConfig != null)
                    {
                        var validationResult = ValidatePassword(request.Password, authConfig);
                        if (!validationResult.IsValid)
                        {
                            throw new AuthenticationException(validationResult.ErrorMessage);
                        }
                    }
                }

                // The caller's payload wins; otherwise the captured one is attached here, so a host that
                // calls the service directly attributes its signups without writing any glue.
                request.Attribution = await ResolveAttributionAsync(request.Attribution);

                var response = await _httpClient.PostAsJsonAsync("api/auth/register", request);

                if (response.IsSuccessStatusCode)
                {
                    var authResponse = await response.Content.ReadFromJsonAsync<AuthenticationResponse>();
                    if (authResponse != null)
                    {
                        await StoreAuthenticationAsync(authResponse);
                        await RaiseAuthenticationChangedAsync(authResponse);
                        // Recorded with the account: a later signup from this browser must not reuse the same touches.
                        await ClearAttributionAsync();
                        return authResponse;
                    }
                }

                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError("Registration failed with status {StatusCode}. Error content: {ErrorContent}", response.StatusCode, errorContent);
                
                try
                {
                    var errorResponse = JsonSerializer.Deserialize<ErrorResponse>(errorContent, CaseInsensitiveJsonOptions);
                    throw new AuthenticationException(errorResponse?.Message ?? $"Registration failed with status {response.StatusCode}");
                }
                catch (JsonException)
                {
                    // If we can't parse the error response, use the raw content
                    throw new AuthenticationException($"Registration failed with status {response.StatusCode}: {errorContent}");
                }
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "Network error during registration");
                throw new AuthenticationException("Network error. Please check your connection and try again.");
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Error parsing registration response");
                throw new AuthenticationException("Invalid response from server");
            }
        }

        public async Task<AuthenticationResponse> RegisterWithTokenAsync(RegistrationRequest request)
        {
            try
            {
                // Validate password requirements before sending to API
                if (!string.IsNullOrEmpty(request.Password))
                {
                    var authConfig = await GetAuthenticationConfigurationAsync(request.AppId);
                    if (authConfig != null)
                    {
                        var validationResult = ValidatePassword(request.Password, authConfig);
                        if (!validationResult.IsValid)
                        {
                            throw new AuthenticationException(validationResult.ErrorMessage);
                        }
                    }
                }

                // Map RegistrationRequest to RegisterUserWithTokenDto (server expects PascalCase)
                _logger.LogDebug("RegisterWithTokenAsync - Request details: RegistrationToken='{RegistrationToken}', ProviderToken='{ProviderToken}', Email='{Email}', Username='{Username}', AppId='{AppId}'", 
                    request.RegistrationToken ?? "NULL", request.ProviderToken ?? "NULL", request.Email, request.Username ?? "NULL", request.AppId);
                
                // The caller's payload wins; otherwise the captured one is attached here, exactly as
                // @wildwood/core's registerWithToken resolves it.
                var attribution = await ResolveAttributionAsync(request.Attribution);

                var tokenRegistrationDto = new
                {
                    Token = request.RegistrationToken,
                    Username = request.Username ?? request.Email, // Fall back to email if username not provided
                    Email = request.Email,
                    Password = request.Password,
                    FirstName = request.FirstName,
                    LastName = request.LastName,
                    AppId = request.AppId,
                    Platform = request.Platform,
                    DeviceInfo = request.DeviceInfo,
                    Attribution = attribution
                };                _logger.LogDebug("RegisterWithTokenAsync - Making registration request to api/userregistration/register-with-token with Email: {Email}, Username: {Username}, AppId: {AppId}, Platform: {Platform}", 
                    request.Email, request.Username ?? request.Email, request.AppId, request.Platform);

                var response = await _httpClient.PostAsJsonAsync("api/userregistration/register-with-token", tokenRegistrationDto);

                if (response.IsSuccessStatusCode)
                {
                    // For token registration, the response might be different
                    // Let's check if it's a RegistrationResponseDto or AuthenticationResponse
                    var responseContent = await response.Content.ReadAsStringAsync();
                    
                    _logger.LogInformation("Raw response content (first 500 chars): {ResponseContent}", 
                        responseContent.Length > 500 ? responseContent.Substring(0, 500) + "..." : responseContent);
                    
                    try
                    {
                        // Try to parse as AuthenticationResponse first
                        _logger.LogDebug("Attempting to parse response as AuthenticationResponse");
                        var authResponse = JsonSerializer.Deserialize<AuthenticationResponse>(responseContent, CaseInsensitiveJsonOptions);
                        _logger.LogDebug("AuthenticationResponse parsed: JwtToken={HasJwtToken}", !string.IsNullOrEmpty(authResponse?.JwtToken));
                        
                        if (authResponse != null && !string.IsNullOrEmpty(authResponse.JwtToken))
                        {
                            _logger.LogInformation("Successful AuthenticationResponse with JWT token");
                            await StoreAuthenticationAsync(authResponse);
                            await RaiseAuthenticationChangedAsync(authResponse);
                            await ClearAttributionAsync();
                            return authResponse;
                        }
                        else
                        {
                            _logger.LogDebug("AuthenticationResponse parsing failed or no JWT token found");
                        }
                    }
                    catch (JsonException ex)
                    {
                        // AuthenticationResponse parsing failed, continue to try RegistrationResponseDto
                        _logger.LogDebug("AuthenticationResponse JSON parsing failed: {Error}", ex.Message);
                    }
                    
                    try
                    {
                        // Try to parse as RegistrationResponseDto
                        _logger.LogDebug("Attempting to parse response as RegistrationResponseDto");
                        var registrationResponse = JsonSerializer.Deserialize<RegistrationResponseDto>(responseContent);
                        _logger.LogInformation("Parsed RegistrationResponseDto: Success={Success}, Message='{Message}', ErrorCode='{ErrorCode}', UserId='{UserId}', CompanyClientId='{CompanyClientId}', AssignedRole={AssignedRole}, RequiresStripeSetup={RequiresStripeSetup}", 
                            registrationResponse?.Success, registrationResponse?.Message, registrationResponse?.ErrorCode, 
                            registrationResponse?.UserId, registrationResponse?.CompanyClientId, registrationResponse?.AssignedRole, registrationResponse?.RequiresStripeSetup);
                        
                        if (registrationResponse != null)
                        {
                            if (registrationResponse.Success)
                            {
                                _logger.LogInformation("Registration response indicates success. Registration completed - user needs to login to authenticate.");
                                // Create a basic AuthenticationResponse for successful registration but don't store it
                                // as authentication data since there's no JWT token
                                var basicResponse = new AuthenticationResponse
                                {
                                    Email = request.Email,
                                    FirstName = request.FirstName,
                                    LastName = request.LastName,
                                    UserId = registrationResponse.UserId ?? string.Empty
                                    // Note: No JWT token - user must login separately for authentication
                                };
                                
                                // Don't store authentication state for registration - only return the response
                                // The UI should handle this by showing a "registration successful, please login" message
                                await RaiseAuthenticationChangedAsync(basicResponse);
                                // A token-less success is still a recorded signup, so the touches go with it.
                                await ClearAttributionAsync();
                                return basicResponse;
                            }
                            else
                            {
                                _logger.LogWarning("Registration response indicates failure: Success={Success}, Message='{Message}', ErrorCode='{ErrorCode}'", 
                                    registrationResponse.Success, registrationResponse.Message, registrationResponse.ErrorCode);
                                
                                // Handle specific error codes appropriately
                                if (registrationResponse.ErrorCode == "USER_EXISTS")
                                {
                                    _logger.LogWarning("User already exists error detected");
                                    throw new AuthenticationException($"User already exists: {registrationResponse.Message}");
                                }
                                else
                                {
                                    var errorMessage = registrationResponse.Message ?? "Registration failed";
                                    _logger.LogError("Registration failed with error: '{ErrorMessage}', ErrorCode: '{ErrorCode}'", errorMessage, registrationResponse.ErrorCode);
                                    throw new AuthenticationException(errorMessage);
                                }
                            }
                        }
                        else
                        {
                            _logger.LogWarning("RegistrationResponseDto parsing returned null");
                        }
                        
                        // If registrationResponse is null, fall through to the fallback logic below
                    }
                    catch (JsonException ex)
                    {
                        // RegistrationResponseDto parsing also failed, continue to fallback
                        _logger.LogError("RegistrationResponseDto JSON parsing failed: {Error}", ex.Message);
                    }
                    
                    // If both parsing attempts fail or return null, log and create a basic response
                    _logger.LogWarning("Unable to parse registration response as either AuthenticationResponse or RegistrationResponseDto. Raw response: {ResponseContent}", responseContent);
                    
                    // Create a basic AuthenticationResponse assuming success since we got HTTP 200
                    // But don't store authentication state since there's no JWT token
                    var fallbackResponse = new AuthenticationResponse
                    {
                        Email = request.Email,
                        FirstName = request.FirstName,
                        LastName = request.LastName
                    };
                    
                    // Don't store authentication state for registration - only return the response
                    await RaiseAuthenticationChangedAsync(fallbackResponse);
                    await ClearAttributionAsync();
                    return fallbackResponse;
                }
                else
                {
                    // Handle non-success HTTP status codes
                    var errorContent = await response.Content.ReadAsStringAsync();
                    _logger.LogError("Token registration failed with status {StatusCode}. Error content: {ErrorContent}", response.StatusCode, errorContent);
                    
                    // Try to parse the error response to get a better error message
                    try
                    {
                        var registrationError = JsonSerializer.Deserialize<RegistrationResponseDto>(errorContent);
                        if (registrationError != null)
                        {
                            if (registrationError.ErrorCode == "USER_EXISTS")
                            {
                                throw new AuthenticationException($"User already exists: {registrationError.Message}");
                            }
                            else
                            {
                                throw new AuthenticationException(registrationError.Message ?? $"Token registration failed with status {response.StatusCode}");
                            }
                        }
                        else
                        {
                            // If we can't deserialize to RegistrationResponseDto, try generic error handling
                            throw new AuthenticationException($"Token registration failed with status {response.StatusCode}");
                        }
                    }
                    catch (JsonException)
                    {
                        // If we can't parse as RegistrationResponseDto, try generic ErrorResponse
                        try
                        {
                            var errorResponse = JsonSerializer.Deserialize<ErrorResponse>(errorContent, CaseInsensitiveJsonOptions);
                            throw new AuthenticationException(errorResponse?.Message ?? $"Token registration failed with status {response.StatusCode}");
                        }
                        catch (JsonException)
                        {
                            // If we can't parse the error response, use the raw content
                            throw new AuthenticationException($"Token registration failed with status {response.StatusCode}: {errorContent}");
                        }
                    }
                }
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "Network error during token registration");
                throw new AuthenticationException("Network error. Please check your connection and try again.");
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Error parsing token registration response");
                throw new AuthenticationException("Invalid response from server");
            }
        }

        public Task<AuthenticationResponse> AuthenticateWithProviderAsync(string providerName, string appId)
        {
            // The OAuth popup flow is handled by the component directly:
            // 1. Call GetOAuthAuthorizeUrlAsync to get the authorization URL
            // 2. Open the URL in a popup via JS interop (wildwoodOAuth.openPopup)
            // 3. The callback endpoint handles code exchange and returns AuthenticationResponse
            // 4. The popup posts the response back via postMessage
            //
            // This method is kept for interface compatibility. If you need to authenticate
            // with a provider token directly, use LoginAsync with ProviderName/ProviderToken set.
            throw new InvalidOperationException(
                "OAuth authentication is handled via popup flow. " +
                "Use GetOAuthAuthorizeUrlAsync + JS interop instead.");
        }

        public async Task<string?> GetOAuthAuthorizeUrlAsync(string providerName, string appId)
        {
            try
            {
                var response = await _httpClient.GetAsync(
                    $"api/auth/oauth/{appId}/authorize?provider={Uri.EscapeDataString(providerName)}");

                if (response.IsSuccessStatusCode)
                {
                    var result = await response.Content.ReadFromJsonAsync<OAuthAuthorizeResponse>();
                    return result?.AuthorizationUrl;
                }

                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError("Failed to get OAuth authorize URL for {Provider}. Status: {Status}, Response: {Response}",
                    providerName, response.StatusCode, errorContent);
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting OAuth authorize URL for {Provider}", providerName);
                return null;
            }
        }

        public async Task<List<AuthProvider>> GetAvailableProvidersAsync()
        {
            try
            {
                var response = await _httpClient.GetAsync("api/auth/providers");

                if (response.IsSuccessStatusCode)
                {
                    var providers = await response.Content.ReadFromJsonAsync<List<AuthProvider>>();
                    return providers ?? new List<AuthProvider>();
                }

                return new List<AuthProvider>();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting available providers");
                return new List<AuthProvider>();
            }
        }

        public async Task<List<AuthProvider>> GetAvailableProvidersAsync(string appId)
        {
            try
            {
                var response = await _httpClient.GetAsync($"api/AppComponentConfigurations/{appId}/auth-providers");

                if (response.IsSuccessStatusCode)
                {
                    var configResponse = await response.Content.ReadFromJsonAsync<AppComponentAuthProvidersResponse>();
                    if (configResponse?.AuthProviders != null)
                    {
                        // Filter to only enabled providers without LINQ
                        var enabledProviders = new List<AuthProvider>();
                        foreach (var provider in configResponse.AuthProviders)
                        {
                            if (provider.IsEnabled)
                            {
                                enabledProviders.Add(new AuthProvider
                                {
                                    Name = provider.ProviderName,
                                    DisplayName = provider.DisplayName,
                                    Icon = provider.Icon,
                                    IsEnabled = provider.IsEnabled,
                                    ClientId = provider.ClientId,
                                    RedirectUri = provider.RedirectUri,
                                    ButtonText = provider.ButtonText
                                });
                            }
                        }
                        
                        // Sort by DisplayName without LINQ
                        enabledProviders.Sort((p1, p2) => string.Compare(p1.DisplayName, p2.DisplayName, StringComparison.OrdinalIgnoreCase));
                        return enabledProviders;
                    }
                }

                return new List<AuthProvider>();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting available providers for app {AppId}", appId);
                return new List<AuthProvider>();
            }
        }

        public async Task<CaptchaConfiguration?> GetCaptchaConfigurationAsync(string appId)
        {
            try
            {
                if (string.IsNullOrEmpty(appId))
                {
                    _logger.LogWarning("AppId is not provided, cannot get captcha configuration");
                    return null;
                }

                var response = await _httpClient.GetAsync($"api/AppComponentConfigurations/{appId}/captcha");

                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadFromJsonAsync<CaptchaConfiguration>();
                }

                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    // An app with no CAPTCHA configured is the normal case, not a fault: every login
                    // page load would otherwise log a warning.
                    _logger.LogDebug("No captcha configuration for app {AppId} (404)", appId);
                }
                else
                {
                    _logger.LogWarning("Failed to get captcha configuration for app {AppId}. Status: {StatusCode}", appId, response.StatusCode);
                }
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting captcha configuration for app {AppId}", appId);
                return null;
            }
        }

        public async Task<AuthenticationConfiguration?> GetAuthenticationConfigurationAsync(string appId)
        {
            // Retries live in WildwoodRetryHandler on the shared WildwoodAPI HttpClient, which
            // already replays this GET on 5xx and network failures with exponential backoff.
            // A loop here as well would multiply out to 9 attempts with compounding delay.
            try
            {
                _logger.LogInformation("Attempting to get auth configuration for app {AppId}", appId);

                var response = await _httpClient.GetAsync($"api/AppComponentConfigurations/{appId}/auth-configuration");

                _logger.LogInformation("Auth configuration response for app {AppId}: StatusCode={StatusCode}", appId, response.StatusCode);

                if (response.IsSuccessStatusCode)
                {
                    var content = await response.Content.ReadAsStringAsync();
                    _logger.LogDebug("Auth configuration response content (first 500 chars): {Content}",
                        content.Length > 500 ? content.Substring(0, 500) : content);

                    var config = System.Text.Json.JsonSerializer.Deserialize<AuthenticationConfiguration>(
                        content,
                        new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                    if (config != null)
                    {
                        _logger.LogInformation("Successfully loaded auth configuration for app {AppId}. IsEnabled={IsEnabled}, AllowTokenRegistration={AllowTokenRegistration}, AllowOpenRegistration={AllowOpenRegistration}",
                            appId, config.IsEnabled, config.AllowTokenRegistration, config.AllowOpenRegistration);
                    }
                    else
                    {
                        _logger.LogWarning("Auth configuration deserialization returned null for app {AppId}", appId);
                    }

                    return config;
                }

                _logger.LogWarning("GetAuthenticationConfigurationAsync for app {AppId} returned {StatusCode}", appId, response.StatusCode);
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting authentication configuration for app {AppId}", appId);
                return null;
            }
        }

        public async Task<bool> ValidateLicenseTokenAsync(string token)
        {
            try
            {
                var request = new { Token = token };
                var response = await _httpClient.PostAsJsonAsync("api/auth/validate-license", request);

                if (response.IsSuccessStatusCode)
                {
                    var result = await response.Content.ReadFromJsonAsync<LicenseValidationResult>();
                    return result?.IsValid ?? false;
                }

                return false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error validating license token");
                return false;
            }
        }

        public async Task<(bool IsValid, string ErrorMessage)> ValidatePasswordAsync(string password, string appId)
        {
            try
            {
                if (string.IsNullOrEmpty(password))
                {
                    return (false, "Password is required.");
                }
                
                var authConfig = await GetAuthenticationConfigurationAsync(appId);
                if (authConfig == null)
                {
                    return (true, "No password requirements configured.");
                }

                return ValidatePassword(password, authConfig);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error validating password for app {AppId}", appId);
                return (false, "Unable to validate password requirements.");
            }
        }

        public async Task<string> GetPasswordRequirementsAsync(string appId)
        {
            try
            {
                var authConfig = await GetAuthenticationConfigurationAsync(appId);
                if (authConfig == null)
                {
                    return "No specific password requirements.";
                }

                return GetPasswordRequirementsText(authConfig);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting password requirements for app {AppId}", appId);
                return "Unable to retrieve password requirements.";
            }
        }

        public async Task LogoutAsync()
        {
            try
            {
                var refreshToken = await _localStorage.GetItemWithMigrationAsync<string>(
                    WildwoodStorageKeys.RefreshToken, WildwoodStorageKeys.Legacy.RefreshToken);
                if (!string.IsNullOrEmpty(refreshToken))
                {
                    var content = new StringContent(
                        JsonSerializer.Serialize(new { RefreshToken = refreshToken }),
                        System.Text.Encoding.UTF8,
                        "application/json");
                    await _httpClient.PostAsync("api/auth/revoke-token", content);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Revoke token API call failed, clearing local tokens anyway");
            }
            finally
            {
                await ClearAuthenticationAsync();
                // A sign-out drops a claim that is still waiting for a session, as @wildwood/core does
                // on its authChanged(null).
                _queuedAttributionClaim = null;
                OnLogout?.Invoke();
            }
        }

        public async Task<bool> RefreshTokenAsync()
        {
            try
            {
                var refreshToken = await _localStorage.GetItemWithMigrationAsync<string>(
                    WildwoodStorageKeys.RefreshToken, WildwoodStorageKeys.Legacy.RefreshToken);
                if (string.IsNullOrEmpty(refreshToken))
                    return false;

                // Clear any expired JWT from the Authorization header before refreshing.
                // The refresh endpoint should not require a valid JWT - only the refresh token.
                _httpClient.DefaultRequestHeaders.Authorization = null;

                var request = new { RefreshToken = refreshToken };
                var response = await _httpClient.PostAsJsonAsync("api/auth/refresh-token", request);

                if (response.IsSuccessStatusCode)
                {
                    var authResponse = await response.Content.ReadFromJsonAsync<AuthenticationResponse>();
                    if (authResponse != null)
                    {
                        // The refresh-token endpoint never returns requiresPasswordReset, so
                        // storing its response verbatim would clear a pending forced reset and a
                        // user who refreshed before resetting would silently stop being asked.
                        // Carry the prior flag forward (true stays true; false never becomes
                        // true), mirroring @wildwood/core authService.refreshToken.
                        var prior = await _localStorage.GetItemWithMigrationAsync<AuthenticationResponse>(
                            WildwoodStorageKeys.User, WildwoodStorageKeys.Legacy.User);
                        if (prior?.RequiresPasswordReset == true)
                        {
                            authResponse.RequiresPasswordReset = true;
                        }

                        await StoreAuthenticationAsync(authResponse);
                        await RaiseAuthenticationChangedAsync(authResponse);
                        return true;
                    }
                }

                // Only clear stored tokens when the server explicitly rejects the refresh token
                // (400 Bad Request = invalid/revoked token, 401 Unauthorized = token expired).
                // Do NOT clear on 5xx server errors or network issues - the refresh token
                // may still be valid and a retry could succeed.
                var statusCode = (int)response.StatusCode;
                if (statusCode == 400 || statusCode == 401)
                {
                    _logger.LogWarning("Refresh token rejected by server (HTTP {StatusCode}) - clearing stored tokens", statusCode);
                    await ClearAuthenticationAsync();
                }
                else
                {
                    _logger.LogWarning("Token refresh failed with HTTP {StatusCode} - keeping stored tokens for retry", statusCode);
                }
                return false;
            }
            catch (Exception ex)
            {
                // Network errors, timeouts, etc. - do NOT clear tokens.
                // The refresh token is likely still valid, allow retry.
                _logger.LogError(ex, "Error refreshing token (network/transient) - keeping stored tokens for retry");
                return false;
            }
        }

        public async Task<bool> ResetPasswordAsync(string newPassword, string confirmPassword, string appId, string? resetToken = null)
        {
            try
            {
                _logger.LogInformation("Attempting password reset for app: {AppId}", appId);

                var payload = new WildwoodResetPasswordRequest
                {
                    NewPassword = newPassword,
                    ConfirmPassword = confirmPassword,
                    AppId = appId,
                    ResetToken = string.IsNullOrEmpty(resetToken) ? null : resetToken
                };

                // The bearer goes on THIS request, never on the shared client:
                // RefreshTokenAsync nulls DefaultRequestHeaders.Authorization, so a reset that
                // leaned on the client-level header 401'd after any refresh. An emailed reset
                // token is the one anonymous case (the JS SDK's skipAuth path). Same idiom as
                // Services/DisclaimerService.cs CreateRequest.
                using var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/reset-password");
                if (payload.ResetToken is null)
                {
                    var accessToken = await _localStorage.GetItemWithMigrationAsync<string>(
                        WildwoodStorageKeys.AccessToken, WildwoodStorageKeys.Legacy.AccessToken);
                    if (!string.IsNullOrEmpty(accessToken))
                    {
                        request.Headers.Authorization =
                            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
                    }
                }

                request.Content = JsonContent.Create(payload);
                var response = await _httpClient.SendAsync(request);

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("Password reset successful");
                    return true;
                }

                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("Password reset failed: {StatusCode} - {Content}",
                    response.StatusCode, errorContent);

                // Try to parse the error message
                try
                {
                    var errorResponse = System.Text.Json.JsonSerializer.Deserialize<ApiErrorResponse>(errorContent);
                    throw new InvalidOperationException(errorResponse?.Message ?? "Password reset failed");
                }
                catch (System.Text.Json.JsonException)
                {
                    throw new InvalidOperationException($"Password reset failed: {errorContent}");
                }
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                _logger.LogError(ex, "Error during password reset");
                throw new InvalidOperationException($"Password reset failed: {ex.Message}");
            }
        }

        public async Task<bool> RequestPasswordResetAsync(string email, string appId)
        {
            try
            {
                _logger.LogInformation("Requesting password reset for email: {Email}, app: {AppId}", email, appId);

                var request = new
                {
                    Email = email,
                    AppId = appId
                };

                var response = await _httpClient.PostAsJsonAsync("api/auth/forgot-password", request);

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("Password reset request submitted successfully");
                    return true;
                }

                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("Password reset request failed: {StatusCode} - {Content}",
                    response.StatusCode, errorContent);

                // Try to parse the error message
                try
                {
                    var errorResponse = System.Text.Json.JsonSerializer.Deserialize<ApiErrorResponse>(errorContent);
                    throw new InvalidOperationException(errorResponse?.Message ?? "Password reset request failed");
                }
                catch (System.Text.Json.JsonException)
                {
                    throw new InvalidOperationException($"Password reset request failed: {errorContent}");
                }
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                _logger.LogError(ex, "Error during password reset request");
                throw new InvalidOperationException($"Password reset request failed: {ex.Message}");
            }
        }

        private async Task StoreAuthenticationAsync(AuthenticationResponse response)
        {
            _logger.LogInformation("🔐 Storing authentication data for user: {Email}", response.Email ?? "Unknown");
            _logger.LogInformation("🔑 JWT Token length: {TokenLength}", response.JwtToken?.Length ?? 0);
            _logger.LogInformation("🔄 Refresh Token length: {RefreshTokenLength}", response.RefreshToken?.Length ?? 0);

            await _localStorage.SetItemAsync(WildwoodStorageKeys.AccessToken, response.JwtToken);
            await _localStorage.SetItemAsync(WildwoodStorageKeys.RefreshToken, response.RefreshToken);
            await _localStorage.SetItemAsync(WildwoodStorageKeys.User, response);

            // Set authorization header for future requests
            _httpClient.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", response.JwtToken);
            
            _logger.LogInformation("✅ Authorization header set on AuthenticationService HttpClient");
            _logger.LogInformation("🔑 Bearer token preview: {TokenPreview}...", 
                response.JwtToken?.Substring(0, Math.Min(20, response.JwtToken.Length)) ?? "null");
        }

        private async Task ClearAuthenticationAsync()
        {
            await _localStorage.RemoveItemAsync(WildwoodStorageKeys.AccessToken);
            await _localStorage.RemoveItemAsync(WildwoodStorageKeys.RefreshToken);
            await _localStorage.RemoveItemAsync(WildwoodStorageKeys.User);
            // Also clear any leftover legacy-keyed values from pre-ww_ versions.
            await _localStorage.RemoveItemAsync(WildwoodStorageKeys.Legacy.AccessToken);
            await _localStorage.RemoveItemAsync(WildwoodStorageKeys.Legacy.RefreshToken);
            await _localStorage.RemoveItemAsync(WildwoodStorageKeys.Legacy.User);

            // Clear authorization header
            _httpClient.DefaultRequestHeaders.Authorization = null;
        }

        private (bool IsValid, string ErrorMessage) ValidatePassword(string password, AuthenticationConfiguration config)
        {
            if (string.IsNullOrEmpty(password))
                return (false, "Password is required.");

            if (password.Length < config.PasswordMinimumLength)
                return (false, $"Password must be at least {config.PasswordMinimumLength} characters long.");

            if (config.PasswordRequireUppercase && !HasUppercaseCharacter(password))
                return (false, "Password must contain at least one uppercase letter (A-Z).");

            if (config.PasswordRequireLowercase && !HasLowercaseCharacter(password))
                return (false, "Password must contain at least one lowercase letter (a-z).");

            if (config.PasswordRequireDigit && !HasDigitCharacter(password))
                return (false, "Password must contain at least one number (0-9).");

            if (config.PasswordRequireSpecialChar && !HasSpecialCharacter(password))
                return (false, "Password must contain at least one special character (!@#$%^&*).");

            return (true, "Password meets all requirements.");
        }

        private bool HasUppercaseCharacter(string password)
        {
            foreach (char c in password)
            {
                if (char.IsUpper(c))
                    return true;
            }
            return false;
        }

        private bool HasLowercaseCharacter(string password)
        {
            foreach (char c in password)
            {
                if (char.IsLower(c))
                    return true;
            }
            return false;
        }

        private bool HasDigitCharacter(string password)
        {
            foreach (char c in password)
            {
                if (char.IsDigit(c))
                    return true;
            }
            return false;
        }

        private bool HasSpecialCharacter(string password)
        {
            foreach (char c in password)
            {
                if (!char.IsLetterOrDigit(c))
                    return true;
            }
            return false;
        }

        private string GetPasswordRequirementsText(AuthenticationConfiguration config)
        {
            var requirements = new List<string>();
            
            requirements.Add($"at least {config.PasswordMinimumLength} characters");
            
            if (config.PasswordRequireUppercase)
                requirements.Add("uppercase letters (A-Z)");
            if (config.PasswordRequireLowercase)
                requirements.Add("lowercase letters (a-z)");
            if (config.PasswordRequireDigit)
                requirements.Add("numbers (0-9)");
            if (config.PasswordRequireSpecialChar)
                requirements.Add("special characters (!@#$%^&*)");

            if (requirements.Count == 1)
                return $"Password must have {requirements[0]}.";

            if (requirements.Count == 2)
                return $"Password must have {requirements[0]} and {requirements[1]}.";

            // Build "all but last" string without LINQ
            var allButLastItems = new string[requirements.Count - 1];
            for (int i = 0; i < requirements.Count - 1; i++)
            {
                allButLastItems[i] = requirements[i];
            }
            var allButLast = string.Join(", ", allButLastItems);
            var lastItem = requirements[requirements.Count - 1];
            return $"Password must have {allButLast}, and {lastItem}.";
        }

        public async Task<bool> HasRegistrationTokensAsync(string appId)
        {
            try
            {
                // Check if there are active registration tokens for this app
                var response = await _httpClient.GetAsync($"api/registrationtokens/app/{appId}/has-tokens");
                
                if (response.IsSuccessStatusCode)
                {
                    var result = await response.Content.ReadFromJsonAsync<bool>();
                    return result;
                }
                
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking registration tokens for app {AppId}", appId);
                return false;
            }
        }

        public async Task<bool> ValidateRegistrationTokenAsync(string token)
        {
            try
            {
                // Validate the registration token
                var response = await _httpClient.GetAsync($"api/registrationtokens/validate-simple/{token}");

                if (response.IsSuccessStatusCode)
                {
                    var result = await response.Content.ReadFromJsonAsync<bool>();
                    return result;
                }

                return false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error validating registration token {Token}", token);
                return false;
            }
        }

        public async Task<WildwoodComponents.Shared.Models.RegistrationTokenDetails?> GetRegistrationTokenDetailsAsync(
            string token, string? appId = null)
        {
            try
            {
                var encodedToken = Uri.EscapeDataString(token ?? string.Empty);
                var appQuery = string.IsNullOrEmpty(appId) ? string.Empty : $"?appId={Uri.EscapeDataString(appId!)}";
                var response = await _httpClient.GetAsync($"api/registrationtokens/validate-detailed/{encodedToken}{appQuery}");

                // "Details unreadable" is NOT "token invalid": a server that predates this route,
                // or a transport failure, must let the caller fall back to the plain validity
                // check rather than tell the registrant their token is bad.
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Registration token details unavailable: HTTP {StatusCode}", (int)response.StatusCode);
                    return null;
                }

                var details = await response.Content.ReadFromJsonAsync<WildwoodComponents.Shared.Models.RegistrationTokenDetails>();
                if (details is null) return null;

                details.AppGrants ??= new List<WildwoodComponents.Shared.Models.RegistrationTokenAppGrant>();
                return details;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading registration token details");
                return null;
            }
        }

        #region Passkey/WebAuthn Methods

        public async Task<object> GetPasskeyAuthenticationOptionsAsync(string appId)
        {
            try
            {
                _logger.LogInformation("Getting passkey authentication options for app: {AppId}", appId);

                var request = new { AppId = appId };
                var response = await _httpClient.PostAsJsonAsync("api/webauthn/authenticate/options", request);

                if (response.IsSuccessStatusCode)
                {
                    var options = await response.Content.ReadFromJsonAsync<JsonElement>();
                    if (options.ValueKind != JsonValueKind.Object)
                        throw new InvalidOperationException("Failed to get authentication options.");
                    // The API only accepts an assertion against the challenge it issued, identified by this id.
                    _passkeySessions.Remember(options);
                    return options;
                }

                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("Failed to get passkey authentication options: {StatusCode} - {Content}",
                    response.StatusCode, errorContent);

                try
                {
                    var errorResponse = JsonSerializer.Deserialize<ApiErrorResponse>(errorContent);
                    throw new InvalidOperationException(errorResponse?.Message ?? "Failed to get passkey authentication options.");
                }
                catch (JsonException)
                {
                    throw new InvalidOperationException($"Failed to get passkey authentication options: {errorContent}");
                }
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                _logger.LogError(ex, "Error getting passkey authentication options");
                throw new InvalidOperationException($"Failed to get passkey authentication options: {ex.Message}");
            }
        }

        public Task<AuthenticationResponse> VerifyPasskeyAuthenticationAsync(string appId, JsonElement credential)
            => VerifyPasskeyAuthenticationAsync(appId, credential, null);

        public async Task<AuthenticationResponse> VerifyPasskeyAuthenticationAsync(
            string appId, JsonElement credential, string? sessionId)
        {
            try
            {
                _logger.LogInformation("Verifying passkey authentication for app: {AppId}", appId);

                // Build the request with the credential data. The remembered session is always
                // TAKEN (so the cache does not keep it), and an explicit one wins over it.
                var remembered = _passkeySessions.Take(
                    credential.GetProperty("response").GetProperty("clientDataJSON").GetString());
                sessionId ??= remembered;
                var request = new
                {
                    AppId = appId,
                    SessionId = sessionId,
                    Id = credential.GetProperty("id").GetString(),
                    RawId = credential.GetProperty("rawId").GetString(),
                    Type = credential.GetProperty("type").GetString(),
                    Response = new
                    {
                        ClientDataJSON = credential.GetProperty("response").GetProperty("clientDataJSON").GetString(),
                        AuthenticatorData = credential.GetProperty("response").GetProperty("authenticatorData").GetString(),
                        Signature = credential.GetProperty("response").GetProperty("signature").GetString(),
                        UserHandle = credential.GetProperty("response").TryGetProperty("userHandle", out var userHandle)
                            ? userHandle.GetString()
                            : null
                    }
                };

                var response = await _httpClient.PostAsJsonAsync("api/webauthn/authenticate", request);

                if (response.IsSuccessStatusCode)
                {
                    var authResponse = await response.Content.ReadFromJsonAsync<AuthenticationResponse>();
                    if (authResponse != null)
                    {
                        await StoreAuthenticationAsync(authResponse);
                        await RaiseAuthenticationChangedAsync(authResponse);
                        return authResponse;
                    }
                    throw new InvalidOperationException("Invalid response from passkey authentication.");
                }

                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("Passkey authentication failed: {StatusCode} - {Content}",
                    response.StatusCode, errorContent);

                try
                {
                    var errorResponse = JsonSerializer.Deserialize<ApiErrorResponse>(errorContent);
                    throw new InvalidOperationException(errorResponse?.Message ?? "Passkey authentication failed.");
                }
                catch (JsonException)
                {
                    throw new InvalidOperationException($"Passkey authentication failed: {errorContent}");
                }
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                _logger.LogError(ex, "Error during passkey authentication");
                throw new InvalidOperationException($"Passkey authentication failed: {ex.Message}");
            }
        }

        public async Task<object> GetPasskeyRegistrationOptionsAsync(string appId)
        {
            try
            {
                _logger.LogInformation("Getting passkey registration options for app: {AppId}", appId);

                var request = new { AppId = appId };
                var response = await _httpClient.PostAsJsonAsync("api/webauthn/register/options", request);

                if (response.IsSuccessStatusCode)
                {
                    var options = await response.Content.ReadFromJsonAsync<object>();
                    return options ?? throw new InvalidOperationException("Failed to get registration options.");
                }

                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("Failed to get passkey registration options: {StatusCode} - {Content}",
                    response.StatusCode, errorContent);

                try
                {
                    var errorResponse = JsonSerializer.Deserialize<ApiErrorResponse>(errorContent);
                    throw new InvalidOperationException(errorResponse?.Message ?? "Failed to get passkey registration options.");
                }
                catch (JsonException)
                {
                    throw new InvalidOperationException($"Failed to get passkey registration options: {errorContent}");
                }
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                _logger.LogError(ex, "Error getting passkey registration options");
                throw new InvalidOperationException($"Failed to get passkey registration options: {ex.Message}");
            }
        }

        public async Task CompletePasskeyRegistrationAsync(string appId, JsonElement credential)
        {
            try
            {
                _logger.LogInformation("Completing passkey registration for app: {AppId}", appId);

                // Build the request with the credential data
                var request = new
                {
                    AppId = appId,
                    Id = credential.GetProperty("id").GetString(),
                    RawId = credential.GetProperty("rawId").GetString(),
                    Type = credential.GetProperty("type").GetString(),
                    Response = new
                    {
                        ClientDataJSON = credential.GetProperty("response").GetProperty("clientDataJSON").GetString(),
                        AttestationObject = credential.GetProperty("response").GetProperty("attestationObject").GetString(),
                        Transports = credential.GetProperty("response").TryGetProperty("transports", out var transports)
                            ? transports.EnumerateArray().Select(t => t.GetString()).ToArray()
                            : null
                    }
                };

                var response = await _httpClient.PostAsJsonAsync("api/webauthn/register", request);

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("Passkey registration completed successfully");
                    return;
                }

                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("Passkey registration failed: {StatusCode} - {Content}",
                    response.StatusCode, errorContent);

                try
                {
                    var errorResponse = JsonSerializer.Deserialize<ApiErrorResponse>(errorContent);
                    throw new InvalidOperationException(errorResponse?.Message ?? "Passkey registration failed.");
                }
                catch (JsonException)
                {
                    throw new InvalidOperationException($"Passkey registration failed: {errorContent}");
                }
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                _logger.LogError(ex, "Error during passkey registration");
                throw new InvalidOperationException($"Passkey registration failed: {ex.Message}");
            }
        }

        #endregion

        #region Two-Factor Authentication Methods

        public async Task<TwoFactorSendCodeResponse> SendTwoFactorCodeAsync(string sessionId)
        {
            try
            {
                _logger.LogInformation("Sending 2FA verification code for session: {SessionId}", sessionId);

                var request = new TwoFactorSendCodeRequest { SessionId = sessionId };
                var response = await _httpClient.PostAsJsonAsync("api/twofactor/send-code", request);

                if (response.IsSuccessStatusCode)
                {
                    var result = await response.Content.ReadFromJsonAsync<TwoFactorSendCodeResponse>();
                    return result ?? new TwoFactorSendCodeResponse { Success = false, ErrorMessage = "Failed to parse response" };
                }

                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("Failed to send 2FA code: {StatusCode} - {Content}", response.StatusCode, errorContent);

                try
                {
                    var errorResponse = JsonSerializer.Deserialize<ApiErrorResponse>(errorContent);
                    return new TwoFactorSendCodeResponse { Success = false, ErrorMessage = errorResponse?.Message ?? "Failed to send verification code" };
                }
                catch (JsonException)
                {
                    return new TwoFactorSendCodeResponse { Success = false, ErrorMessage = $"Failed to send verification code: {errorContent}" };
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error sending 2FA code");
                return new TwoFactorSendCodeResponse { Success = false, ErrorMessage = $"Error sending verification code: {ex.Message}" };
            }
        }

        public async Task<TwoFactorVerifyResponse> VerifyTwoFactorCodeAsync(TwoFactorVerifyRequest request)
        {
            try
            {
                _logger.LogInformation("Verifying 2FA code for session: {SessionId}", request.SessionId);

                var response = await _httpClient.PostAsJsonAsync("api/twofactor/verify", request);

                if (response.IsSuccessStatusCode)
                {
                    var result = await response.Content.ReadFromJsonAsync<TwoFactorVerifyResponse>();
                    if (result?.Success == true && result.AuthResponse != null)
                    {
                        await StoreAuthenticationAsync(result.AuthResponse);
                        await RaiseAuthenticationChangedAsync(result.AuthResponse);
                    }
                    return result ?? new TwoFactorVerifyResponse { Success = false, ErrorMessage = "Failed to parse response" };
                }

                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("Failed to verify 2FA code: {StatusCode} - {Content}", response.StatusCode, errorContent);

                try
                {
                    var errorResponse = JsonSerializer.Deserialize<ApiErrorResponse>(errorContent);
                    return new TwoFactorVerifyResponse { Success = false, ErrorMessage = errorResponse?.Message ?? "Verification failed" };
                }
                catch (JsonException)
                {
                    return new TwoFactorVerifyResponse { Success = false, ErrorMessage = $"Verification failed: {errorContent}" };
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error verifying 2FA code");
                return new TwoFactorVerifyResponse { Success = false, ErrorMessage = $"Error verifying code: {ex.Message}" };
            }
        }

        public async Task<TwoFactorVerifyResponse> VerifyTwoFactorRecoveryCodeAsync(string sessionId, string recoveryCode, string ipAddress)
        {
            try
            {
                _logger.LogInformation("Verifying 2FA recovery code for session: {SessionId}", sessionId);

                var request = new
                {
                    SessionId = sessionId,
                    RecoveryCode = recoveryCode,
                    IpAddress = ipAddress
                };
                var response = await _httpClient.PostAsJsonAsync("api/twofactor/recovery", request);

                if (response.IsSuccessStatusCode)
                {
                    var result = await response.Content.ReadFromJsonAsync<TwoFactorVerifyResponse>();
                    if (result?.Success == true && result.AuthResponse != null)
                    {
                        await StoreAuthenticationAsync(result.AuthResponse);
                        await RaiseAuthenticationChangedAsync(result.AuthResponse);
                    }
                    return result ?? new TwoFactorVerifyResponse { Success = false, ErrorMessage = "Failed to parse response" };
                }

                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("Failed to verify recovery code: {StatusCode} - {Content}", response.StatusCode, errorContent);

                try
                {
                    var errorResponse = JsonSerializer.Deserialize<ApiErrorResponse>(errorContent);
                    return new TwoFactorVerifyResponse { Success = false, ErrorMessage = errorResponse?.Message ?? "Recovery code verification failed" };
                }
                catch (JsonException)
                {
                    return new TwoFactorVerifyResponse { Success = false, ErrorMessage = $"Recovery code verification failed: {errorContent}" };
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error verifying recovery code");
                return new TwoFactorVerifyResponse { Success = false, ErrorMessage = $"Error verifying recovery code: {ex.Message}" };
            }
        }

        #endregion
    }

    public class AuthenticationException : Exception
    {
        public AuthenticationException(string message) : base(message) { }
        public AuthenticationException(string message, Exception innerException) : base(message, innerException) { }
    }

    public class ErrorResponse
    {
        public string? Message { get; set; }
        public string? Detail { get; set; }
        public string? ErrorCode { get; set; }
    }

    public class LicenseValidationResult
    {
        public bool IsValid { get; set; }
        public string? ErrorMessage { get; set; }
    }
}
