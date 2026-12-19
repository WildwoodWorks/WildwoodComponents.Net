using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using WildwoodComponents.Shared.Models;

namespace WildwoodComponents.Blazor.Services
{
    /// <summary>
    /// The signed-in user's own account: delete it (GDPR Art. 17) and download a copy of their data
    /// (Art. 15 and 20), over api/account. Every call acts on the user the token belongs to; there is
    /// no user id to pass.
    /// </summary>
    public interface IAccountDeletionService
    {
        void SetApiBaseUrl(string baseUrl);
        void SetAuthToken(string token);

        /// <summary>The app's deletion settings, how this user confirms, and any scheduled deletion.</summary>
        Task<AccountDeletionStatus> GetStatusAsync();

        /// <summary>Emails a one-time code, for users whose confirmation is "emailCode".</summary>
        Task SendConfirmationCodeAsync();

        /// <summary>Schedules the deletion (or erases at once when the grace period is 0).</summary>
        Task<AccountDeletionResult> RequestDeletionAsync(string? password, string? emailCode);

        /// <summary>Cancels a scheduled deletion.</summary>
        Task CancelAsync();

        /// <summary>Downloads the JSON copy of the user's data.</summary>
        Task<AccountDataExport> ExportAsync();
    }

    /// <summary>A refusal or failure from api/account, with the API's code and a message for the user.</summary>
    public class AccountDeletionException : Exception
    {
        public AccountDeletionException(string message, string? code, HttpStatusCode status) : base(message)
        {
            Code = code;
            StatusCode = status;
        }

        /// <summary>e.g. CONFIRMATION_INVALID, ALREADY_SCHEDULED, LAST_COMPANY_ADMIN, EXPORT_TOO_SOON.</summary>
        public string? Code { get; }
        public HttpStatusCode StatusCode { get; }
    }

    /// <inheritdoc />
    public class AccountDeletionService : IAccountDeletionService
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

        private readonly HttpClient _httpClient;
        private readonly ILogger<AccountDeletionService> _logger;
        private string? _token;

        public AccountDeletionService(HttpClient httpClient, ILogger<AccountDeletionService> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        /// <summary>Paths are rooted at "api/", so a base ending in /api is trimmed (same rule as the passkey service).</summary>
        public void SetApiBaseUrl(string baseUrl)
        {
            if (string.IsNullOrEmpty(baseUrl))
                return;
            var root = baseUrl.TrimEnd('/');
            if (root.EndsWith("/api", StringComparison.OrdinalIgnoreCase))
                root = root[..^4];
            var target = new Uri(root + "/");
            // The service is scoped and shared by the component and the banner; a second identical
            // assignment after a request has gone out would throw, so only set it when it changes.
            if (_httpClient.BaseAddress != target)
                _httpClient.BaseAddress = target;
        }

        /// <summary>Kept on the service and put on each request, never on the shared client's default headers.</summary>
        public void SetAuthToken(string token)
        {
            if (!string.IsNullOrEmpty(token))
                _token = token;
        }

        public async Task<AccountDeletionStatus> GetStatusAsync()
        {
            using var response = await SendAsync(HttpMethod.Get, "api/account/deletion");
            await EnsureSuccessAsync(response, "Your account settings could not be loaded.");
            return await response.Content.ReadFromJsonAsync<AccountDeletionStatus>(JsonOptions) ?? new AccountDeletionStatus();
        }

        public async Task SendConfirmationCodeAsync()
        {
            using var response = await SendAsync(HttpMethod.Post, "api/account/deletion/code");
            await EnsureSuccessAsync(response, "The confirmation code could not be sent. Try again shortly.");
        }

        public async Task<AccountDeletionResult> RequestDeletionAsync(string? password, string? emailCode)
        {
            using var response = await SendAsync(HttpMethod.Post, "api/account/deletion",
                JsonContent.Create(new { password, emailCode }, options: JsonOptions));
            await EnsureSuccessAsync(response, "Your account could not be deleted.");
            return await response.Content.ReadFromJsonAsync<AccountDeletionResult>(JsonOptions) ?? new AccountDeletionResult();
        }

        public async Task CancelAsync()
        {
            using var response = await SendAsync(HttpMethod.Delete, "api/account/deletion");
            await EnsureSuccessAsync(response, "The deletion could not be cancelled.");
        }

        public async Task<AccountDataExport> ExportAsync()
        {
            using var response = await SendAsync(HttpMethod.Get, "api/account/export");
            await EnsureSuccessAsync(response, "Your data could not be downloaded.");
            return new AccountDataExport
            {
                Content = await response.Content.ReadAsByteArrayAsync(),
                FileName = response.Content.Headers.ContentDisposition?.FileNameStar
                    ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
                    ?? $"account-export-{DateTime.UtcNow:yyyy-MM-dd}.json",
                ContentType = response.Content.Headers.ContentType?.MediaType ?? "application/json",
            };
        }

        private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content = null)
        {
            var request = new HttpRequestMessage(method, path) { Content = content };
            if (!string.IsNullOrEmpty(_token))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            try
            {
                return await _httpClient.SendAsync(request);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "Account request {Method} {Path} could not reach the API", method, path);
                throw new AccountDeletionException("The service could not be reached. Try again shortly.", null, HttpStatusCode.ServiceUnavailable);
            }
        }

        /// <summary>Turns a non-success response into an exception carrying the API's code and message.</summary>
        private static async Task EnsureSuccessAsync(HttpResponseMessage response, string fallbackMessage)
        {
            if (response.IsSuccessStatusCode)
                return;

            string? code = null;
            string? message = null;
            try
            {
                var body = await response.Content.ReadAsStringAsync();
                if (!string.IsNullOrWhiteSpace(body))
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        if (doc.RootElement.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String)
                            code = c.GetString();
                        if (doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                            message = m.GetString();
                    }
                }
            }
            catch (JsonException)
            {
                // Not JSON: fall back to the generic message.
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized && code == null)
                message = "Your session has ended. Sign in again.";
            throw new AccountDeletionException(message ?? fallbackMessage, code, response.StatusCode);
        }
    }
}
