using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using WildwoodComponents.Razor.Services;

namespace WildwoodComponents.Razor.Controllers;

/// <summary>
/// Same-origin proxy for the AccountDeletion ViewComponent (<c>/api/wildwood-account/*</c>). The
/// browser calls this controller; <see cref="IWildwoodAccountService"/> adds the user's Bearer token
/// from the server session and relays WildwoodAPI's answer unchanged, so the API's own messages
/// (wrong password, already scheduled, try again later) reach the user.
///
/// When the API schedules or completes the deletion it has already ended every session; the local
/// session tokens are cleared here too, so the host shows the user as signed out.
///
/// Host wiring: <c>builder.Services.AddControllers()</c> + <c>app.MapControllers()</c>, and
/// server-side session available, as for the other Wildwood proxies.
/// </summary>
[ApiController]
[Route("api/wildwood-account")]
public class WildwoodAccountProxyController : ControllerBase
{
    private readonly IWildwoodAccountService _service;
    private readonly IWildwoodSessionManager _sessionManager;

    public WildwoodAccountProxyController(IWildwoodAccountService service, IWildwoodSessionManager sessionManager)
    {
        _service = service;
        _sessionManager = sessionManager;
    }

    [HttpGet("deletion")]
    public async Task<IActionResult> Status() => Relay(await _service.ForwardAsync(HttpMethod.Get, "account/deletion"));

    [HttpPost("deletion/code")]
    public async Task<IActionResult> SendCode() => Relay(await _service.ForwardAsync(HttpMethod.Post, "account/deletion/code"));

    [HttpPost("deletion")]
    public async Task<IActionResult> RequestDeletion([FromBody] AccountDeletionProxyRequest? request)
    {
        var response = await _service.ForwardAsync(HttpMethod.Post, "account/deletion",
            new { password = request?.Password, emailCode = request?.EmailCode });
        if (response.StatusCode == StatusCodes.Status200OK)
            _sessionManager.ClearTokens(); // the API ended every session; mirror it locally
        return Relay(response);
    }

    [HttpDelete("deletion")]
    public async Task<IActionResult> Cancel() => Relay(await _service.ForwardAsync(HttpMethod.Delete, "account/deletion"));

    [HttpGet("export")]
    public async Task<IActionResult> Export()
    {
        var response = await _service.ForwardAsync(HttpMethod.Get, "account/export");
        if (response.StatusCode == StatusCodes.Status200OK)
            return File(response.Content, response.ContentType, response.FileName ?? $"account-export-{DateTime.UtcNow:yyyy-MM-dd}.json");
        return Relay(response);
    }

    /// <summary>Relays the API's status, content type and body unchanged (bodies here are small JSON).</summary>
    private IActionResult Relay(WildwoodProxiedResponse response)
    {
        if (response.RetryAfter != null)
            Response.Headers.RetryAfter = response.RetryAfter;
        if (response.Content.Length == 0)
            return StatusCode(response.StatusCode);
        return new ContentResult
        {
            StatusCode = response.StatusCode,
            ContentType = response.ContentType,
            Content = System.Text.Encoding.UTF8.GetString(response.Content),
        };
    }
}

/// <summary>The browser's deletion request body.</summary>
public sealed class AccountDeletionProxyRequest
{
    public string? Password { get; set; }
    public string? EmailCode { get; set; }
}
