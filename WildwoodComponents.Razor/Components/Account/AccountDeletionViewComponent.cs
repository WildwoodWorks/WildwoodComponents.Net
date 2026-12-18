using Microsoft.AspNetCore.Mvc;
using WildwoodComponents.Razor.Models;
using WildwoodComponents.Razor.Services;

namespace WildwoodComponents.Razor.Components.Account;

/// <summary>
/// "Delete my account" (GDPR Art. 17) and "Download my data" (Art. 15 and 20) for the signed-in
/// user. Razor Pages equivalent of the Blazor AccountDeletionComponent. The first render reads the
/// app's settings server-side; account-deletion.js then talks to
/// <see cref="Controllers.WildwoodAccountProxyController"/> (default /api/wildwood-account), which
/// keeps the user's token on the server.
/// </summary>
public class AccountDeletionViewComponent : ViewComponent
{
    private readonly IWildwoodAccountService _accountService;

    public AccountDeletionViewComponent(IWildwoodAccountService accountService)
    {
        _accountService = accountService;
    }

    /// <param name="proxyBaseUrl">Base URL of the account proxy (default /api/wildwood-account).</param>
    /// <param name="signedOutUrl">Where to send the browser after the deletion is scheduled or done (the user is signed out). Empty: stay on the page.</param>
    public async Task<IViewComponentResult> InvokeAsync(string proxyBaseUrl = "/api/wildwood-account", string? signedOutUrl = null)
    {
        var status = await _accountService.GetDeletionStatusAsync();
        return View(new AccountDeletionViewModel
        {
            ProxyBaseUrl = proxyBaseUrl.TrimEnd('/'),
            SignedOutUrl = signedOutUrl,
            Status = status,
        });
    }
}
