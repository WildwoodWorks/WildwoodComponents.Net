using System;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using WildwoodComponents.Blazor.Components.Base;
using WildwoodComponents.Blazor.Services;
using WildwoodComponents.Shared.Models;

namespace WildwoodComponents.Blazor.Components.Account
{
    /// <summary>
    /// A banner for the app's layout that appears only while the signed-in user's account is
    /// scheduled for deletion, with a "Keep my account" button. Signing in does not cancel a
    /// deletion, so without this the user has no reminder. Pass <see cref="Pending"/> from the
    /// sign-in response (AuthenticationResponse.PendingDeletion) to skip the status call.
    /// </summary>
    public partial class PendingDeletionBanner : BaseWildwoodComponent
    {
        [Inject] private IAccountDeletionService AccountService { get; set; } = default!;
        [Inject] private IServiceProvider Services { get; set; } = default!;

        [Parameter] public string? AuthToken { get; set; }
        [Parameter] public string? ApiBaseUrl { get; set; }

        /// <summary>The pending deletion, when the host already has it from sign-in. Otherwise it is fetched.</summary>
        [Parameter] public PendingDeletion? Pending { get; set; }

        /// <summary>Raised after the user cancels the deletion.</summary>
        [Parameter] public EventCallback OnCancelled { get; set; }

        private PendingDeletion? _pending;

        protected override async Task OnComponentInitializedAsync()
        {
            if (!string.IsNullOrEmpty(ApiBaseUrl))
                AccountService.SetApiBaseUrl(ApiBaseUrl);
            if (string.IsNullOrEmpty(AuthToken))
                return; // signed out: nothing to show
            AccountService.SetAuthToken(AuthToken);

            if (Pending != null)
            {
                _pending = Pending;
                return;
            }

            try
            {
                _pending = (await AccountService.GetStatusAsync()).Pending;
            }
            catch (AccountDeletionException)
            {
                // A banner must never break the page it sits on; with no answer it stays hidden.
                _pending = null;
            }
        }

        private async Task Cancel()
        {
            await ExecuteAsync(async () =>
            {
                await AccountService.CancelAsync();
                _pending = null;
                await AccountDeletionComponent.ClearSessionPendingDeletionAsync(Services);
                await OnCancelled.InvokeAsync();
            }, "Cancelling the deletion");
        }

        private static string FormatDate(DateTime utc) =>
            DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("D", CultureInfo.CurrentCulture);
    }
}
