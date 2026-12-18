using System;

namespace WildwoodComponents.Shared.Models;

/// <summary>A scheduled deletion of the signed-in user's account that can still be cancelled.</summary>
public class PendingDeletion
{
    public string RequestId { get; set; } = string.Empty;
    public DateTime ScheduledFor { get; set; }
}

/// <summary>
/// GET api/account/deletion: what the deletion UI needs for the signed-in user and their app.
/// </summary>
public class AccountDeletionStatus
{
    /// <summary>The app lets users delete their own account.</summary>
    public bool Enabled { get; set; }

    /// <summary>Days between the request and the erasure; 0 erases immediately.</summary>
    public int GracePeriodDays { get; set; }

    /// <summary>The app lets users download a copy of their data.</summary>
    public bool ExportEnabled { get; set; }

    /// <summary>How the user confirms: see <see cref="AccountDeletionConfirmation"/>.</summary>
    public string Confirmation { get; set; } = AccountDeletionConfirmation.Password;

    public PendingDeletion? Pending { get; set; }
}

/// <summary>Values of <see cref="AccountDeletionStatus.Confirmation"/>.</summary>
public static class AccountDeletionConfirmation
{
    /// <summary>The user types their password.</summary>
    public const string Password = "password";

    /// <summary>The user has no password: request a code (POST api/account/deletion/code) and type it.</summary>
    public const string EmailCode = "emailCode";

    /// <summary>The app does not ask for confirmation.</summary>
    public const string None = "none";
}

/// <summary>POST api/account/deletion: the result of a deletion request.</summary>
public class AccountDeletionResult
{
    public string RequestId { get; set; } = string.Empty;

    /// <summary>"Scheduled", "Completed" (erased now, grace period 0), or "Processing" (will be retried).</summary>
    public string Status { get; set; } = string.Empty;

    public DateTime? ScheduledFor { get; set; }

    /// <summary>Set when the account was erased immediately. Show it to the user.</summary>
    public string? ErasureReference { get; set; }

    public bool IsCompleted => string.Equals(Status, "Completed", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A downloaded copy of the user's data (GET api/account/export).</summary>
public class AccountDataExport
{
    public byte[] Content { get; set; } = Array.Empty<byte>();
    public string FileName { get; set; } = "account-export.json";
    public string ContentType { get; set; } = "application/json";
}

/// <summary>
/// The body of the signed <c>user.erased</c> webhook Wildwood sends to an app's own backend after
/// erasing a user. Verify it with <see cref="Utilities.ErasureWebhookVerifier"/> before trusting it,
/// then delete everything the app holds for <see cref="UserId"/>. Treat <see cref="EventId"/> as an
/// idempotency key, and ignore events where <see cref="Test"/> is true.
/// </summary>
public class ErasureWebhookEvent
{
    public string Event { get; set; } = string.Empty;
    public string EventId { get; set; } = string.Empty;
    public string OccurredAt { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public string CompanyId { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public bool Test { get; set; }
}
