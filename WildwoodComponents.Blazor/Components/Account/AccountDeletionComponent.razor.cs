using System;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using WildwoodComponents.Blazor.Components.Base;
using WildwoodComponents.Blazor.Services;
using WildwoodComponents.Shared.Models;

namespace WildwoodComponents.Blazor.Components.Account
{
    /// <summary>
    /// Lets the signed-in user delete their account (GDPR Art. 17) and download a copy of their data
    /// (Art. 15 and 20). Reads the app's settings from the API: the grace period, whether the user
    /// confirms with a password or an emailed code, and whether export is on. A deletion that was
    /// already scheduled when the user signed in shows its date and a "Keep my account" button.
    ///
    /// <para>After <see cref="OnDeletionScheduled"/> the user is signed out everywhere, so the host
    /// should sign out locally. After <see cref="OnDeletionCompleted"/> the account no longer exists.</para>
    /// </summary>
    public partial class AccountDeletionComponent : BaseWildwoodComponent
    {
        public const string ConfirmWord = "DELETE";

        [Inject] private IAccountDeletionService AccountService { get; set; } = default!;
        [Inject] private IJSRuntime JS { get; set; } = default!;
        [Inject] private NavigationManager Navigation { get; set; } = default!;
        [Inject] private IServiceProvider Services { get; set; } = default!;

        /// <summary>The signed-in user's access token.</summary>
        [Parameter] public string? AuthToken { get; set; }

        /// <summary>WildwoodAPI base URL; defaults to the one registered with AddWildwoodComponents.</summary>
        [Parameter] public string? ApiBaseUrl { get; set; }

        /// <summary>Raised when the deletion is scheduled. The user is signed out everywhere: sign out locally.</summary>
        [Parameter] public EventCallback<AccountDeletionResult> OnDeletionScheduled { get; set; }

        /// <summary>Raised when the account was erased at once (the app's grace period is 0).</summary>
        [Parameter] public EventCallback<AccountDeletionResult> OnDeletionCompleted { get; set; }

        /// <summary>Raised when the user cancels a scheduled deletion.</summary>
        [Parameter] public EventCallback OnDeletionCancelled { get; set; }

        private AccountDeletionStatus? _status;
        private string? _password;
        private string? _emailCode;
        private string? _confirmText;
        private bool _codeSent;
        private string? _successMessage;
        private string? _erasureReference;
        private bool _erased;
        private PendingDeletion? _scheduled; // requested here, just now

        protected override async Task OnComponentInitializedAsync()
        {
            if (!string.IsNullOrEmpty(ApiBaseUrl))
                AccountService.SetApiBaseUrl(ApiBaseUrl);
            if (!string.IsNullOrEmpty(AuthToken))
                AccountService.SetAuthToken(AuthToken);

            await ExecuteAsync(async () => _status = await AccountService.GetStatusAsync(), "Loading account settings");
        }

        private string DeletionExplanation =>
            _status == null || _status.GracePeriodDays <= 0
                ? "This deletes your account and your personal data right away. It cannot be undone."
                : $"You'll be signed out everywhere, and your account and personal data will be deleted in {_status.GracePeriodDays} day{(_status.GracePeriodDays == 1 ? "" : "s")}. Sign back in before then to keep your account.";

        private bool CanSubmit
        {
            get
            {
                if (IsLoading || _status == null)
                    return false;
                if (!string.Equals(_confirmText?.Trim(), ConfirmWord, StringComparison.Ordinal))
                    return false;
                if (_status.Confirmation == AccountDeletionConfirmation.Password)
                    return !string.IsNullOrEmpty(_password);
                if (_status.Confirmation == AccountDeletionConfirmation.EmailCode)
                    return _codeSent && !string.IsNullOrWhiteSpace(_emailCode);
                return true;
            }
        }

        private async Task SendCode()
        {
            _successMessage = null;
            await ExecuteAsync(async () =>
            {
                await AccountService.SendConfirmationCodeAsync();
                _codeSent = true;
                _successMessage = "We've emailed you a code. It works for a few minutes.";
            }, "Sending a confirmation code");
        }

        private async Task RequestDeletion()
        {
            if (!CanSubmit)
                return;
            _successMessage = null;
            await ExecuteAsync(async () =>
            {
                var result = await AccountService.RequestDeletionAsync(_password, _emailCode);
                _password = null;
                _emailCode = null;
                _confirmText = null;

                if (result.IsCompleted)
                {
                    _erased = true;
                    _erasureReference = result.ErasureReference;
                    await OnDeletionCompleted.InvokeAsync(result);
                }
                else if (string.Equals(result.Status, "Processing", StringComparison.OrdinalIgnoreCase))
                {
                    // An immediate erasure that hit a temporary problem: the platform retries it and the
                    // session is intact, so nothing is raised that would make the host sign the user out.
                    _successMessage = "Your account is being deleted. This can take a few minutes, and we'll email you when it's done.";
                    try
                    {
                        _status = await AccountService.GetStatusAsync();
                    }
                    catch (AccountDeletionException)
                    {
                        // The request itself went through; the status on screen can stay as it was.
                    }
                }
                else
                {
                    _scheduled = new PendingDeletion
                    {
                        RequestId = result.RequestId,
                        ScheduledFor = result.ScheduledFor ?? DateTime.UtcNow,
                    };
                    _successMessage = "Your account is scheduled for deletion. We've emailed you the details.";
                    await OnDeletionScheduled.InvokeAsync(result);
                }
            }, "Deleting your account");
        }

        private async Task CancelDeletion()
        {
            _successMessage = null;
            await ExecuteAsync(async () =>
            {
                await AccountService.CancelAsync();
                _status!.Pending = null;
                await ClearSessionPendingDeletionAsync(Services);
                _successMessage = "Your account will not be deleted.";
                await OnDeletionCancelled.InvokeAsync();
            }, "Cancelling the deletion");
        }

        /// <summary>Hosts that manage tokens themselves have no session manager; there is nothing to clear then.</summary>
        internal static Task ClearSessionPendingDeletionAsync(IServiceProvider services) =>
            services.GetService<IWildwoodSessionManager>()?.ClearPendingDeletionAsync() ?? Task.CompletedTask;

        private async Task DownloadExport()
        {
            _successMessage = null;
            await ExecuteAsync(async () =>
            {
                var export = await AccountService.ExportAsync();
                var url = new Uri(new Uri(Navigation.BaseUri), AccountDownloadScript.RelativePath).ToString();
                var module = await JS.InvokeAsync<IJSObjectReference>("import", url);
                await module.InvokeVoidAsync("downloadFile", export.FileName, export.ContentType, Convert.ToBase64String(export.Content));
            }, "Downloading your data");
        }

        private static string FormatDate(DateTime utc) =>
            DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("D", CultureInfo.CurrentCulture);
    }

    /// <summary>Location of the download helper module shipped in this package's static web assets.</summary>
    public static class AccountDownloadScript
    {
        public const string RelativePath = "_content/WildwoodComponents.Blazor/js/account-download.js";
    }
}
