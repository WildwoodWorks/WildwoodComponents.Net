using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace WildwoodComponents.Blazor.Services
{
    /// <summary>
    /// Loads the library's webauthn.js (which defines window.webauthnRegister / webauthnAuthenticate /
    /// webauthnIsSupported) on demand. Hosts were expected to add a script tag for it and most never did,
    /// so the passkey button silently never appeared. A dynamic import runs the script once per page
    /// (the browser caches the module by URL); a host that also loaded it classically is unaffected.
    /// </summary>
    public static class WebAuthnScript
    {
        public const string RelativePath = "_content/WildwoodComponents.Blazor/js/webauthn.js";

        /// <returns>False when the script could not be loaded (the caller treats WebAuthn as unsupported).</returns>
        public static async Task<bool> EnsureLoadedAsync(IJSRuntime js, NavigationManager navigation)
        {
            try
            {
                // Resolve against the app's base URI so a host under a path base still finds it.
                var url = new Uri(new Uri(navigation.BaseUri), RelativePath).ToString();
                await js.InvokeAsync<IJSObjectReference>("import", url);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>What webauthn.js gives the browser when the server sends no timeout.</summary>
        private const int DefaultCeremonyTimeoutMs = 60000;

        /// <summary>Time past the browser's own limit, so the browser reports a timeout before this call does.</summary>
        private static readonly TimeSpan CeremonyMargin = TimeSpan.FromSeconds(30);

        /// <summary>
        /// Runs <c>webauthnRegister</c> or <c>webauthnAuthenticate</c> and waits as long as the browser prompt
        /// may stay open. Blazor Server cancels a plain interop call after one minute, which is less than it
        /// takes to scan a QR code and approve on a phone: the prompt finished and nothing received the answer.
        /// </summary>
        /// <exception cref="TimeoutException">The prompt was not answered in time.</exception>
        public static async Task<JsonElement> RunCeremonyAsync(IJSRuntime js, string function, object options)
        {
            try
            {
                return await js.InvokeAsync<JsonElement>(function, CeremonyLimit(options), options);
            }
            catch (TaskCanceledException ex)
            {
                throw new TimeoutException("The passkey prompt timed out. Please try again.", ex);
            }
        }

        /// <summary>The <c>timeout</c> in the server's options (milliseconds) plus the margin.</summary>
        internal static TimeSpan CeremonyLimit(object options)
        {
            var timeoutMs = options is JsonElement { ValueKind: JsonValueKind.Object } json
                && json.TryGetProperty("timeout", out var value)
                && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out var parsed)
                && parsed > 0
                    ? parsed
                    : DefaultCeremonyTimeoutMs;
            return TimeSpan.FromMilliseconds(timeoutMs) + CeremonyMargin;
        }
    }
}
