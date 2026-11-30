using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WildwoodComponents.Shared.Utilities;
using WildwoodComponents.WebForms.Models;
using WildwoodComponents.WebForms.Services;

namespace WildwoodComponents.WebForms.Controls
{
    /// <summary>
    /// Code behind <c>AuthenticationControl.ascx</c>: sign-in, registration, password
    /// reset and two-factor entry. The WebForms counterpart of the Razor package's
    /// <c>AuthenticationViewComponent</c>, exposing the same parameters as control
    /// properties.
    /// </summary>
    /// <example>
    /// <code>
    /// &lt;%@ Register TagPrefix="ww" TagName="Authentication"
    ///              Src="~/Controls/Wildwood/AuthenticationControl.ascx" %&gt;
    /// ...
    /// &lt;ww:Authentication runat="server" ReturnUrl="~/Default.aspx" Title="Welcome back" /&gt;
    /// </code>
    /// </example>
    /// <remarks>
    /// Only one instance belongs on a page: the markup carries fixed element ids, the same
    /// constraint the Razor component has.
    /// </remarks>
    public abstract class AuthenticationControlBase : WildwoodControlBase
    {
        private AuthConfigResponse? _config;

        /// <summary>Where the browser goes once signed in. Must be a local path.</summary>
        public string ReturnUrl { get; set; } = "/";

        /// <summary>
        /// The site's proxy endpoint. Points at the handler the package installs; change
        /// it only if you moved or replaced that handler.
        /// </summary>
        public string ProxyBaseUrl { get; set; } = "~/Handlers/Wildwood/WildwoodAuthProxy.ashx";

        /// <summary>
        /// Whether to offer registration. Registration is shown only when this is true AND
        /// the app's own configuration allows it.
        /// </summary>
        public bool AllowRegistration { get; set; } = true;

        /// <summary>Heading on the sign-in card.</summary>
        public string Title { get; set; } = "Welcome";

        /// <summary>Sub-heading on the sign-in card.</summary>
        public string Subtitle { get; set; } = "Sign in to your account";

        /// <summary>
        /// Page that starts a social sign-in. Receives <c>provider</c> and
        /// <c>returnUrl</c> in the query string.
        /// </summary>
        public string ExternalLoginPath { get; set; } = "~/Account/ExternalLogin.aspx";

        /// <summary>
        /// When set, the sign-in footer's "Register" link navigates here instead of opening the
        /// control's own registration view - for sites whose sign-up lives on its own page. Still
        /// hidden when <see cref="AllowRegistration"/> or the app's configuration says no. Accepts an
        /// application-relative (~/) path. Mirrors the Razor component's registerUrl.
        /// </summary>
        public string? RegisterUrl { get; set; }

        /// <summary>The register URL as the browser should use it, or empty when unset.</summary>
        protected string ResolvedRegisterUrl
        {
            get { return ResolvePath(RegisterUrl); }
        }

        /// <summary>
        /// The page hosting the two-factor settings control, linked from the view shown when the app
        /// requires two-factor and the user has none. Accepts an application-relative (~/) path.
        /// Mirrors the Razor component's twoFactorSetupUrl. Unset: the view explains the
        /// requirement and offers only Continue.
        /// </summary>
        public string? TwoFactorSetupUrl { get; set; }

        /// <summary>The two-factor setup URL as the browser should use it, or empty when unset.</summary>
        protected string ResolvedTwoFactorSetupUrl
        {
            get { return ResolvePath(TwoFactorSetupUrl); }
        }

        /// <summary>Whether the in-control registration view is rendered: registration is allowed and
        /// the host has not taken sign-up over with <see cref="RegisterUrl"/>.</summary>
        protected bool RenderRegisterView
        {
            get { return EffectiveAllowRegistration && ResolvedRegisterUrl.Length == 0; }
        }

        /// <summary>The app's authentication configuration, read during initialisation.</summary>
        protected AuthConfigResponse Config
        {
            get { return _config ?? (_config = new AuthConfigResponse { AllowRegistration = true }); }
        }

        /// <summary>
        /// Whether the registration view is rendered: both this control and the app must
        /// permit it.
        /// </summary>
        protected bool EffectiveAllowRegistration
        {
            get { return AllowRegistration && Config.AllowRegistration; }
        }

        /// <summary>Whether the app has two-factor authentication switched on.</summary>
        protected bool EffectiveEnableTwoFactor
        {
            get { return Config.EnableTwoFactor; }
        }

        /// <summary>
        /// Social providers to offer, or an empty list. The <c>Passkey</c> provider is the passkey
        /// button, never a social sign-in link.
        /// </summary>
        protected List<string> ExternalProviders
        {
            get
            {
                var providers = new List<string>();
                foreach (var provider in Config.ExternalProviders ?? new List<string>())
                {
                    if (!PasskeySignIn.IsPasskeyProvider(provider))
                    {
                        providers.Add(provider);
                    }
                }
                return providers;
            }
        }

        /// <summary>
        /// Show "Sign in with Passkey" when passkeys are enabled for the app and the browser
        /// supports WebAuthn. Defaults to <c>true</c>.
        /// </summary>
        public bool ShowPasskeySignIn { get; set; } = true;

        private bool _passkeyEnabled;

        /// <summary>
        /// Render the passkey button: the control allows it and the server reports passkeys enabled
        /// for the app. It renders hidden; the script shows it only when the browser supports WebAuthn.
        /// </summary>
        protected bool PasskeySignInEnabled
        {
            get { return PasskeySignIn.ShouldShow(ShowPasskeySignIn, _passkeyEnabled); }
        }

        /// <summary>The proxy URL as the browser should call it.</summary>
        protected string ResolvedProxyUrl
        {
            get { return ResolvePath(ProxyBaseUrl).TrimEnd('/'); }
        }

        /// <summary>The post-sign-in destination as the browser should use it.</summary>
        protected string ResolvedReturnUrl
        {
            get
            {
                var resolved = ResolvePath(ReturnUrl);
                return string.IsNullOrEmpty(resolved) ? "/" : resolved;
            }
        }

        /// <inheritdoc />
        protected override void OnInit(EventArgs e)
        {
            base.OnInit(e);
            WarnIfInsideUpdatePanel();

            // Read-only, and tolerant: GetAuthConfigAsync answers with permissive defaults
            // when the API cannot be reached, so the sign-in form still renders.
            QueueDataFetch(async () =>
            {
                _config = await WildwoodWebForms.Auth.GetAuthConfigAsync().ConfigureAwait(false);
            });

            // Passkey sign-in: asked only when the control allows it and the configured auth service
            // supports it. IsPasskeyEnabledAsync answers false on any failure.
            if (ShowPasskeySignIn && WildwoodWebForms.Auth is IWildwoodPasskeySignInService passkeys)
            {
                QueueDataFetch(async () =>
                {
                    _passkeyEnabled = await passkeys.IsPasskeyEnabledAsync().ConfigureAwait(false);
                });
            }
        }

        /// <inheritdoc />
        protected override void OnPreRender(EventArgs e)
        {
            base.OnPreRender(e);
            RegisterComponentAssets("authentication");
        }

        /// <summary>
        /// Builds the href for one social provider's sign-in link.
        /// </summary>
        /// <param name="provider">Provider name as the API reported it.</param>
        protected string ExternalLoginUrl(string provider)
        {
            var separator = ResolvePath(ExternalLoginPath).IndexOf('?') >= 0 ? "&" : "?";
            return ResolvePath(ExternalLoginPath)
                   + separator
                   + "provider=" + Uri.EscapeDataString(provider ?? string.Empty)
                   + "&returnUrl=" + Uri.EscapeDataString(ResolvedReturnUrl);
        }

        /// <summary>
        /// Bootstrap Icons class for a provider, matching the Razor view's mapping.
        /// </summary>
        /// <param name="provider">Provider name as the API reported it.</param>
        protected static string ExternalProviderIcon(string provider)
        {
            switch ((provider ?? string.Empty).ToLowerInvariant())
            {
                case "google": return "bi-google";
                case "microsoft": return "bi-microsoft";
                case "facebook": return "bi-facebook";
                case "apple": return "bi-apple";
                default: return "bi-box-arrow-in-right";
            }
        }
    }
}
