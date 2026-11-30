using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using WildwoodComponents.WebForms.Models;

namespace WildwoodComponents.WebForms.Services
{
    /// <summary>
    /// Passkey sign-in for the Authentication control. Mirrors the Razor package's
    /// <c>IsPasskeyEnabledAsync</c> / <c>GetPasskeyAuthenticationOptionsAsync</c> /
    /// <c>VerifyPasskeyAuthenticationAsync</c> and calls the same endpoints.
    /// </summary>
    /// <remarks>
    /// A separate interface rather than new members on <see cref="IWildwoodAuthService"/>:
    /// .NET Framework has no default interface methods, so adding members there would break every
    /// host implementation. <see cref="WildwoodAuthService"/> implements both; the control and the
    /// proxy handler use this one only when the configured auth service does, and otherwise behave
    /// as if passkeys were off.
    /// </remarks>
    public interface IWildwoodPasskeySignInService
    {
        /// <summary>
        /// Whether the server reports passkeys enabled for the app. Any failure answers false.
        /// </summary>
        Task<bool> IsPasskeyEnabledAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// The WebAuthn authentication options, as the raw JSON the API returned, or null when
        /// they could not be fetched.
        /// </summary>
        Task<string?> GetPasskeyAuthenticationOptionsAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Verifies the browser's passkey assertion and, on success, stores the tokens exactly as
        /// <see cref="IWildwoodAuthService.LoginAsync"/> does.
        /// </summary>
        /// <param name="credential">The assertion the browser produced.</param>
        /// <param name="sessionId">The challenge session from the options the browser was given.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        Task<AuthResult> VerifyPasskeyAuthenticationAsync(
            JsonElement credential,
            string? sessionId,
            CancellationToken cancellationToken = default);
    }
}
