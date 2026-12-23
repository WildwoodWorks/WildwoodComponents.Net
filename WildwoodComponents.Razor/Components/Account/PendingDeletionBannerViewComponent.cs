using Microsoft.AspNetCore.Mvc;
using WildwoodComponents.Razor.Models;
using WildwoodComponents.Razor.Services;
using WildwoodComponents.Shared.Models;

namespace WildwoodComponents.Razor.Components.Account;

/// <summary>
/// A banner for the app's layout that appears only while the signed-in user's account is scheduled
/// for deletion, with a "Keep my account" button. Signing in does not cancel a deletion, so without
/// this the user has no reminder. Razor Pages equivalent of the Blazor PendingDeletionBanner;
/// account-deletion.js cancels through <see cref="Controllers.WildwoodAccountProxyController"/>.
/// </summary>
public class PendingDeletionBannerViewComponent : ViewComponent
{
    private readonly IWildwoodAccountService _accountService;
    private readonly IWildwoodSessionManager _sessionManager;

    public PendingDeletionBannerViewComponent(IWildwoodAccountService accountService, IWildwoodSessionManager sessionManager)
    {
        _accountService = accountService;
        _sessionManager = sessionManager;
    }

    /// <param name="proxyBaseUrl">Base URL of the account proxy (default /api/wildwood-account).</param>
    /// <param name="pending">The pending deletion, when the host already has it from sign-in (WildwoodAuthenticateResponse.PendingDeletion). Otherwise it is fetched on each render.</param>
    public async Task<IViewComponentResult> InvokeAsync(string proxyBaseUrl = "/api/wildwood-account", PendingDeletion? pending = null)
    {
        if (string.IsNullOrEmpty(_sessionManager.GetAccessToken()))
            return Content(string.Empty); // signed out: nothing to show

        pending ??= (await _accountService.GetDeletionStatusAsync())?.Pending;
        if (pending == null)
            return Content(string.Empty);

        return View(new PendingDeletionBannerViewModel
        {
            ProxyBaseUrl = proxyBaseUrl.TrimEnd('/'),
            Pending = pending,
        });
    }
}
