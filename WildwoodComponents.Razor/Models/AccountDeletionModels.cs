using WildwoodComponents.Shared.Models;

namespace WildwoodComponents.Razor.Models;

/// <summary>View model for the AccountDeletion ViewComponent.</summary>
public class AccountDeletionViewModel
{
    public string ComponentId { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string ProxyBaseUrl { get; set; } = "/api/wildwood-account";
    public string? SignedOutUrl { get; set; }

    /// <summary>Null when the status could not be read (signed out, or the API is unreachable).</summary>
    public AccountDeletionStatus? Status { get; set; }
}

/// <summary>View model for the PendingDeletionBanner ViewComponent.</summary>
public class PendingDeletionBannerViewModel
{
    public string ProxyBaseUrl { get; set; } = "/api/wildwood-account";
    public PendingDeletion Pending { get; set; } = new();
}
