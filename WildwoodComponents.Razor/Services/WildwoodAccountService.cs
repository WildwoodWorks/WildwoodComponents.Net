using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WildwoodComponents.Shared.Models;

namespace WildwoodComponents.Razor.Services;

/// <summary>
/// The signed-in user's own account over WildwoodAPI's api/account endpoints: deletion (GDPR
/// Art. 17) and data export (Art. 15 and 20). The Bearer token comes from the server session and is
/// put on each request, never on the client's default headers, and never reaches the browser.
/// </summary>
public interface IWildwoodAccountService
{
    /// <summary>The deletion status for the first render, or null when it could not be read.</summary>
    Task<AccountDeletionStatus?> GetDeletionStatusAsync();

    /// <summary>Forwards one api/account call and returns the API's response as-is (for the proxy).</summary>
    Task<WildwoodProxiedResponse> ForwardAsync(HttpMethod method, string path, object? body = null);
}

/// <summary>An API response relayed unchanged to the browser.</summary>
public sealed class WildwoodProxiedResponse
{
    public int StatusCode { get; init; }
    public byte[] Content { get; init; } = Array.Empty<byte>();
    public string ContentType { get; init; } = "application/json";
    public string? FileName { get; init; }
    public string? RetryAfter { get; init; }
}

/// <inheritdoc />
public class WildwoodAccountService : IWildwoodAccountService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Only these api/account paths can be forwarded.</summary>
    private static readonly string[] AllowedPaths = { "account/deletion", "account/deletion/code", "account/export" };

    private readonly HttpClient _httpClient;
    private readonly IWildwoodSessionManager _sessionManager;
    private readonly ILogger<WildwoodAccountService> _logger;

    public WildwoodAccountService(HttpClient httpClient, IWildwoodSessionManager sessionManager, ILogger<WildwoodAccountService> logger)
    {
        _httpClient = httpClient;
        _sessionManager = sessionManager;
        _logger = logger;
    }

    public async Task<AccountDeletionStatus?> GetDeletionStatusAsync()
    {
        try
        {
            var response = await ForwardAsync(HttpMethod.Get, "account/deletion");
            if (response.StatusCode != (int)HttpStatusCode.OK)
                return null;
            return JsonSerializer.Deserialize<AccountDeletionStatus>(response.Content, JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the account deletion status");
            return null;
        }
    }

    public async Task<WildwoodProxiedResponse> ForwardAsync(HttpMethod method, string path, object? body = null)
    {
        if (Array.IndexOf(AllowedPaths, path) < 0)
            throw new ArgumentException("Not an account endpoint.", nameof(path));

        using var request = new HttpRequestMessage(method, path);
        var token = _sessionManager.GetAccessToken();
        if (token is { Length: > 0 })
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null)
            request.Content = JsonContent.Create(body, options: JsonOptions);

        try
        {
            using var response = await _httpClient.SendAsync(request);
            return new WildwoodProxiedResponse
            {
                StatusCode = (int)response.StatusCode,
                Content = await response.Content.ReadAsByteArrayAsync(),
                ContentType = response.Content.Headers.ContentType?.MediaType ?? "application/json",
                FileName = response.Content.Headers.ContentDisposition?.FileNameStar
                    ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"'),
                RetryAfter = response.Headers.RetryAfter?.Delta is { } delta
                    ? ((int)delta.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : null,
            };
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Account request {Method} {Path} could not reach the API", method, path);
            return new WildwoodProxiedResponse
            {
                StatusCode = (int)HttpStatusCode.BadGateway,
                Content = JsonSerializer.SerializeToUtf8Bytes(new { message = "The service could not be reached. Try again shortly." }),
            };
        }
    }
}
