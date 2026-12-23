<%--
    Wildwood Authentication control.

    Inherits from a compiled type in WildwoodComponents.WebForms and has no CodeFile, so
    the ASP.NET runtime compiles this markup against that base class: there is nothing
    here for you to build.

    Register it once per page and drop it in:

        <%@ Register TagPrefix="ww" TagName="Authentication"
                     Src="~/Controls/Wildwood/AuthenticationControl.ascx" %>

        <ww:Authentication runat="server" ReturnUrl="~/Default.aspx" />

    Customising: copy this file rather than editing it in place. A NuGet update replaces
    files it still recognises and silently keeps ones you changed, so an edited copy here
    would freeze at this version. Point your Src= at the copy and leave Inherits= alone.

    The containers below are <div data-ww-form>, not <form>: an .aspx page already sits
    inside one <form runat="server">, HTML forbids nesting another, and a browser would
    drop the inner tag entirely. wildwood-forms.js gives these divs the submit and
    validation behaviour a form would have.

    Requires Bootstrap 5 CSS (class names only) and, for the provider icons,
    Bootstrap Icons.
--%>
<%@ Control Language="C#" Inherits="WildwoodComponents.WebForms.Controls.AuthenticationControlBase" %>

<div class="ww-auth-component" id="ww-auth-component"
     data-proxy-url="<%= Attr(ResolvedProxyUrl) %>"
     data-return-url="<%= Attr(ResolvedReturnUrl) %>"
     data-allow-registration="<%= Attr(EffectiveAllowRegistration) %>"
     data-enable-2fa="<%= Attr(EffectiveEnableTwoFactor) %>"
     data-register-url="<%= Attr(ResolvedRegisterUrl) %>"
     data-two-factor-setup-url="<%= Attr(ResolvedTwoFactorSetupUrl) %>">

    <%-- Error/success message area --%>
    <div id="ww-auth-message" class="ww-alert" style="display:none;"></div>

    <%-- ===== LOGIN ===== --%>
    <div id="ww-login-view" class="ww-auth-view">
        <div class="ww-card">
            <div class="ww-card-header">
                <h2><%= Text(Title) %></h2>
                <p><%= Text(Subtitle) %></p>
            </div>
            <div class="ww-card-body">
                <div id="ww-login-form" data-ww-form role="form">
                    <div class="mb-3">
                        <label for="ww-login-username" class="form-label">Username</label>
                        <input type="text" class="form-control" id="ww-login-username" name="username"
                               autocomplete="username" required />
                        <div class="invalid-feedback">Please enter your username.</div>
                    </div>

                    <div class="mb-3">
                        <label for="ww-login-password" class="form-label">Password</label>
                        <div class="input-group has-validation ww-password-group">
                            <input type="password" class="form-control" id="ww-login-password" name="password"
                                   autocomplete="current-password" required />
                            <button type="button" class="btn btn-outline-secondary ww-password-toggle"
                                    data-ww-password-toggle="ww-login-password" aria-label="Show password"
                                    aria-pressed="false" tabindex="-1">
                                <svg class="ww-eye" width="16" height="16" viewBox="0 0 24 24" fill="none"
                                     stroke="currentColor" stroke-width="2" stroke-linecap="round"
                                     stroke-linejoin="round" aria-hidden="true" focusable="false">
                                    <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" />
                                    <circle cx="12" cy="12" r="3" />
                                </svg>
                                <svg class="ww-eye-off" width="16" height="16" viewBox="0 0 24 24" fill="none"
                                     stroke="currentColor" stroke-width="2" stroke-linecap="round"
                                     stroke-linejoin="round" aria-hidden="true" focusable="false">
                                    <path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94" />
                                    <path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19" />
                                    <path d="M14.12 14.12a3 3 0 1 1-4.24-4.24" />
                                    <line x1="1" y1="1" x2="23" y2="23" />
                                </svg>
                            </button>
                            <div class="invalid-feedback">Please enter your password.</div>
                        </div>
                    </div>

                    <div class="mb-3 form-check">
                        <input type="checkbox" class="form-check-input" id="ww-login-remember" name="rememberMe" />
                        <label class="form-check-label" for="ww-login-remember">Remember me</label>
                    </div>

                    <div class="mb-3 d-grid">
                        <%-- type="button": a submit button would post the host page back. --%>
                        <button type="button" data-ww-submit class="btn btn-primary" id="ww-login-submit">
                            <span class="ww-btn-text">Sign in</span>
                            <span class="ww-btn-spinner" style="display:none;">
                                <span class="ww-spinner"></span> Signing in...
                            </span>
                        </button>
                    </div>
                </div>

                <% if (PasskeySignInEnabled) { %>
                <%-- Hidden until authentication.js confirms the browser supports WebAuthn. The
                     hidden attribute sits on a plain wrapper: Bootstrap's d-grid is !important. --%>
                <div id="ww-passkey-signin-group" hidden>
                    <div class="mb-3 d-grid">
                        <button type="button" class="btn btn-outline-primary" id="ww-passkey-signin"
                                data-ww-passkey-signin="">
                            <span class="ww-btn-text">Sign in with Passkey</span>
                            <span class="ww-btn-spinner" style="display:none;">
                                <span class="ww-spinner"></span> Waiting for your passkey...
                            </span>
                        </button>
                    </div>
                    <p class="small mb-3" role="status" data-ww-passkey-note="unfinished" hidden>Passkey sign-in did not finish. If this device has no passkey yet, sign in another way, then add one from your account settings.</p>
                </div>
                <% } %>

                <% if (ExternalProviders.Count > 0) { %>
                <hr />
                <p class="text-center text-muted mb-3">Or sign in with</p>
                <div class="d-grid gap-2">
                    <% foreach (var provider in ExternalProviders) { %>
                    <a href="<%= Attr(ExternalLoginUrl(provider)) %>" class="btn btn-outline-secondary">
                        <i class="bi <%= Attr(ExternalProviderIcon(provider)) %>"></i> <%= Text(provider) %>
                    </a>
                    <% } %>
                </div>
                <% } %>

                <div class="mt-3 text-center">
                    <a href="#" id="ww-show-forgot" class="text-decoration-none">Forgot your password?</a>
                </div>

                <% if (EffectiveAllowRegistration) { %>
                <div class="mt-2 text-center">
                    <span class="text-muted">Don't have an account?</span>
                    <a href="#" id="ww-show-register" class="text-decoration-none">Register</a>
                </div>
                <% } %>
            </div>
        </div>
    </div>

    <%-- ===== REGISTER =====
         Not rendered when RegisterUrl is set: the host owns sign-up, and the footer link
         navigates there instead of switching views. --%>
    <% if (RenderRegisterView) { %>
    <div id="ww-register-view" class="ww-auth-view" style="display:none;">
        <div class="ww-card">
            <div class="ww-card-header">
                <h2>Create Account</h2>
                <p><%= Text(Subtitle) %></p>
            </div>
            <div class="ww-card-body">
                <div id="ww-register-form" data-ww-form role="form">
                    <div class="row">
                        <div class="col-md-6 mb-3">
                            <label for="ww-reg-firstname" class="form-label">First Name</label>
                            <input type="text" class="form-control" id="ww-reg-firstname" name="firstName" required />
                            <div class="invalid-feedback">First name is required.</div>
                        </div>
                        <div class="col-md-6 mb-3">
                            <label for="ww-reg-lastname" class="form-label">Last Name</label>
                            <input type="text" class="form-control" id="ww-reg-lastname" name="lastName" required />
                            <div class="invalid-feedback">Last name is required.</div>
                        </div>
                    </div>

                    <div class="mb-3">
                        <label for="ww-reg-email" class="form-label">Email</label>
                        <input type="email" class="form-control" id="ww-reg-email" name="email"
                               autocomplete="email" required />
                        <div class="invalid-feedback">Please enter a valid email address.</div>
                    </div>

                    <div class="mb-3">
                        <label for="ww-reg-password" class="form-label">Password</label>
                        <div class="input-group has-validation ww-password-group">
                            <input type="password" class="form-control" id="ww-reg-password" name="password"
                                   autocomplete="new-password" required minlength="8" />
                            <button type="button" class="btn btn-outline-secondary ww-password-toggle"
                                    data-ww-password-toggle="ww-reg-password" aria-label="Show password"
                                    aria-pressed="false" tabindex="-1">
                                <svg class="ww-eye" width="16" height="16" viewBox="0 0 24 24" fill="none"
                                     stroke="currentColor" stroke-width="2" stroke-linecap="round"
                                     stroke-linejoin="round" aria-hidden="true" focusable="false">
                                    <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" />
                                    <circle cx="12" cy="12" r="3" />
                                </svg>
                                <svg class="ww-eye-off" width="16" height="16" viewBox="0 0 24 24" fill="none"
                                     stroke="currentColor" stroke-width="2" stroke-linecap="round"
                                     stroke-linejoin="round" aria-hidden="true" focusable="false">
                                    <path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94" />
                                    <path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19" />
                                    <path d="M14.12 14.12a3 3 0 1 1-4.24-4.24" />
                                    <line x1="1" y1="1" x2="23" y2="23" />
                                </svg>
                            </button>
                            <div class="invalid-feedback">Password must be at least 8 characters.</div>
                        </div>
                    </div>

                    <div class="mb-3">
                        <label for="ww-reg-confirm" class="form-label">Confirm Password</label>
                        <div class="input-group has-validation ww-password-group">
                            <input type="password" class="form-control" id="ww-reg-confirm" name="confirmPassword"
                                   autocomplete="new-password" required />
                            <button type="button" class="btn btn-outline-secondary ww-password-toggle"
                                    data-ww-password-toggle="ww-reg-confirm" aria-label="Show password"
                                    aria-pressed="false" tabindex="-1">
                                <svg class="ww-eye" width="16" height="16" viewBox="0 0 24 24" fill="none"
                                     stroke="currentColor" stroke-width="2" stroke-linecap="round"
                                     stroke-linejoin="round" aria-hidden="true" focusable="false">
                                    <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" />
                                    <circle cx="12" cy="12" r="3" />
                                </svg>
                                <svg class="ww-eye-off" width="16" height="16" viewBox="0 0 24 24" fill="none"
                                     stroke="currentColor" stroke-width="2" stroke-linecap="round"
                                     stroke-linejoin="round" aria-hidden="true" focusable="false">
                                    <path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94" />
                                    <path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19" />
                                    <path d="M14.12 14.12a3 3 0 1 1-4.24-4.24" />
                                    <line x1="1" y1="1" x2="23" y2="23" />
                                </svg>
                            </button>
                            <div class="invalid-feedback">Passwords must match.</div>
                        </div>
                    </div>

                    <div class="mb-3 d-grid">
                        <button type="button" data-ww-submit class="btn btn-primary" id="ww-register-submit">
                            <span class="ww-btn-text">Create Account</span>
                            <span class="ww-btn-spinner" style="display:none;">
                                <span class="ww-spinner"></span> Creating account...
                            </span>
                        </button>
                    </div>
                </div>

                <div class="mt-3 text-center">
                    <span class="text-muted">Already have an account?</span>
                    <a href="#" id="ww-show-login-from-register" class="text-decoration-none">Sign in</a>
                </div>
            </div>
        </div>
    </div>
    <% } %>

    <%-- ===== FORGOT PASSWORD ===== --%>
    <div id="ww-forgot-view" class="ww-auth-view" style="display:none;">
        <div class="ww-card">
            <div class="ww-card-header">
                <%-- The API emails a TEMPORARY PASSWORD, not a reset link: the user signs in with
                     it and is then forced onto the reset view below. Wording that promises a link
                     describes a flow the platform does not have. --%>
                <h2>Forgot Password</h2>
                <p>Enter your email and we'll send you a temporary password</p>
            </div>
            <div class="ww-card-body">
                <div id="ww-forgot-form" data-ww-form role="form">
                    <div class="mb-3">
                        <label for="ww-forgot-email" class="form-label">Email</label>
                        <input type="email" class="form-control" id="ww-forgot-email" name="email"
                               autocomplete="email" required />
                        <div class="invalid-feedback">Please enter a valid email address.</div>
                    </div>

                    <div class="mb-3 d-grid">
                        <button type="button" data-ww-submit class="btn btn-primary" id="ww-forgot-submit">
                            <span class="ww-btn-text">Send Temporary Password</span>
                            <span class="ww-btn-spinner" style="display:none;">
                                <span class="ww-spinner"></span> Sending...
                            </span>
                        </button>
                    </div>
                </div>

                <div class="mt-3 text-center">
                    <a href="#" id="ww-show-login-from-forgot" class="text-decoration-none">Back to sign in</a>
                </div>
            </div>
        </div>
    </div>

    <%-- ===== TWO-FACTOR ===== --%>
    <div id="ww-2fa-view" class="ww-auth-view" style="display:none;">
        <div class="ww-card">
            <div class="ww-card-header">
                <h2>Two-Factor Authentication</h2>
                <p>Enter the code from your authenticator app</p>
            </div>
            <div class="ww-card-body">
                <div id="ww-2fa-form" data-ww-form role="form">
                    <div class="mb-3">
                        <label for="ww-2fa-code" class="form-label">Verification Code</label>
                        <input type="text" class="form-control" id="ww-2fa-code" name="code"
                               autocomplete="one-time-code" required maxlength="6"
                               pattern="[0-9]{6}" inputmode="numeric" />
                        <div class="invalid-feedback">Please enter a 6-digit code.</div>
                    </div>

                    <div class="mb-3 form-check">
                        <input type="checkbox" class="form-check-input" id="ww-2fa-remember" name="rememberDevice" />
                        <label class="form-check-label" for="ww-2fa-remember">Remember this device</label>
                    </div>

                    <div class="mb-3 d-grid">
                        <button type="button" data-ww-submit class="btn btn-primary" id="ww-2fa-submit">
                            <span class="ww-btn-text">Verify</span>
                            <span class="ww-btn-spinner" style="display:none;">
                                <span class="ww-spinner"></span> Verifying...
                            </span>
                        </button>
                    </div>
                </div>

                <div class="mt-3 text-center">
                    <a href="#" id="ww-show-login-from-2fa" class="text-decoration-none">Back to sign in</a>
                </div>
            </div>
        </div>
    </div>

    <%-- ===== FORCED PASSWORD RESET =====
         Shown when the sign-in response carries requiresPasswordReset — the user authenticated
         with a temporary password (admin-created account, or one issued by forgot-password).
         There is deliberately NO "back to sign in" link: the credentials are already accepted and
         the only way forward is to set a real password. --%>
    <div id="ww-reset-view" class="ww-auth-view" style="display:none;">
        <div class="ww-card">
            <div class="ww-card-header">
                <h2>Password Reset Required</h2>
                <p>You signed in with a temporary password. Please create a new password to continue.</p>
            </div>
            <div class="ww-card-body">
                <div id="ww-reset-form" data-ww-form role="form">
                    <div class="mb-3">
                        <label for="ww-reset-password" class="form-label">New Password</label>
                        <div class="input-group has-validation ww-password-group">
                            <input type="password" class="form-control" id="ww-reset-password" name="newPassword"
                                   autocomplete="new-password" required />
                            <button type="button" class="btn btn-outline-secondary ww-password-toggle"
                                    data-ww-password-toggle="ww-reset-password" aria-label="Show password"
                                    aria-pressed="false" tabindex="-1">
                                <svg class="ww-eye" width="16" height="16" viewBox="0 0 24 24" fill="none"
                                     stroke="currentColor" stroke-width="2" stroke-linecap="round"
                                     stroke-linejoin="round" aria-hidden="true" focusable="false">
                                    <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" />
                                    <circle cx="12" cy="12" r="3" />
                                </svg>
                                <svg class="ww-eye-off" width="16" height="16" viewBox="0 0 24 24" fill="none"
                                     stroke="currentColor" stroke-width="2" stroke-linecap="round"
                                     stroke-linejoin="round" aria-hidden="true" focusable="false">
                                    <path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94" />
                                    <path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19" />
                                    <path d="M14.12 14.12a3 3 0 1 1-4.24-4.24" />
                                    <line x1="1" y1="1" x2="23" y2="23" />
                                </svg>
                            </button>
                            <div class="invalid-feedback">Please enter a new password.</div>
                        </div>
                    </div>

                    <div class="mb-3">
                        <label for="ww-reset-confirm" class="form-label">Confirm New Password</label>
                        <div class="input-group has-validation ww-password-group">
                            <input type="password" class="form-control" id="ww-reset-confirm" name="confirmPassword"
                                   autocomplete="new-password" required />
                            <button type="button" class="btn btn-outline-secondary ww-password-toggle"
                                    data-ww-password-toggle="ww-reset-confirm" aria-label="Show password"
                                    aria-pressed="false" tabindex="-1">
                                <svg class="ww-eye" width="16" height="16" viewBox="0 0 24 24" fill="none"
                                     stroke="currentColor" stroke-width="2" stroke-linecap="round"
                                     stroke-linejoin="round" aria-hidden="true" focusable="false">
                                    <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" />
                                    <circle cx="12" cy="12" r="3" />
                                </svg>
                                <svg class="ww-eye-off" width="16" height="16" viewBox="0 0 24 24" fill="none"
                                     stroke="currentColor" stroke-width="2" stroke-linecap="round"
                                     stroke-linejoin="round" aria-hidden="true" focusable="false">
                                    <path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94" />
                                    <path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19" />
                                    <path d="M14.12 14.12a3 3 0 1 1-4.24-4.24" />
                                    <line x1="1" y1="1" x2="23" y2="23" />
                                </svg>
                            </button>
                            <div class="invalid-feedback">Passwords must match.</div>
                        </div>
                    </div>

                    <div class="mb-3 d-grid">
                        <button type="button" data-ww-submit class="btn btn-primary" id="ww-reset-submit">
                            <span class="ww-btn-text">Set New Password</span>
                            <span class="ww-btn-spinner" style="display:none;">
                                <span class="ww-spinner"></span> Saving...
                            </span>
                        </button>
                    </div>
                </div>
            </div>
        </div>
    </div>

    <%-- ===== TWO-FACTOR ENROLLMENT REQUIRED =====
         Shown when the sign-in answers requiresTwoFactorEnrollment: the app requires two-factor
         and this user has none, so the proxy holds a token restricted to enrollment and issues no
         auth cookie (the forced reset's rule). Continue posts /two-factor-enrollment-complete. --%>
    <div id="ww-enroll-view" class="ww-auth-view" style="display:none;" data-ww-2fa-notice="enrollment-required">
        <div class="ww-card">
            <div class="ww-card-header">
                <h2>Two-Factor Authentication Required</h2>
                <p>This app requires two-factor authentication. Set up a second factor to continue.</p>
            </div>
            <div class="ww-card-body">
                <% if (ResolvedTwoFactorSetupUrl.Length > 0) { %>
                <div class="mb-3 d-grid">
                    <a class="btn btn-outline-primary" id="ww-enroll-setup" href="<%= Attr(ResolvedTwoFactorSetupUrl) %>"
                       target="_blank" rel="noopener">Set up two-factor authentication</a>
                </div>
                <% } %>
                <div class="mb-3 d-grid">
                    <button type="button" class="btn btn-primary" id="ww-enroll-continue">
                        <span class="ww-btn-text">Continue</span>
                        <span class="ww-btn-spinner" style="display:none;">
                            <span class="ww-spinner"></span> Checking...
                        </span>
                    </button>
                </div>
            </div>
        </div>
    </div>
</div>
