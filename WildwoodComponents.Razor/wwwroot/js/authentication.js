/**
 * WildwoodComponents.Razor - Authentication Component JavaScript
 *
 * Handles client-side state transitions and AJAX calls for the
 * AuthenticationViewComponent. Communicates with the consuming app's
 * proxy endpoints (not directly with WildwoodAPI).
 */
(function () {
    'use strict';

    const component = document.getElementById('ww-auth-component');
    if (!component) return;

    const proxyUrl = component.dataset.proxyUrl;
    const returnUrl = component.dataset.returnUrl || '/';
    // Host-owned sign-up: when set, the Register link navigates there instead of toggling to the
    // in-component register view. The link is rendered only when registration is allowed, so a
    // hidden sign-up stays hidden regardless of this value.
    const registerUrl = component.dataset.registerUrl || '';
    const messageEl = document.getElementById('ww-auth-message');

    // 2FA session state (set by login response when 2FA is required)
    let twoFactorSessionId = null;

    // Carried from the login form so the forced-reset POST can name the user it is
    // finishing sign-in for. The server has the token; it does not have the identity.
    let pendingUsername = null;

    // ===== View switching =====
    const views = {
        login: document.getElementById('ww-login-view'),
        register: document.getElementById('ww-register-view'),
        forgot: document.getElementById('ww-forgot-view'),
        twoFactor: document.getElementById('ww-2fa-view'),
        reset: document.getElementById('ww-reset-view'),
        enroll: document.getElementById('ww-enroll-view')
    };

    function showView(name) {
        Object.values(views).forEach(v => { if (v) v.style.display = 'none'; });
        if (views[name]) views[name].style.display = 'block';
        hideMessage();
    }

    // Navigation links
    bindClick('ww-show-register', () => {
        if (registerUrl) {
            window.location.href = registerUrl;
            return;
        }
        showView('register');
    });
    bindClick('ww-show-forgot', () => showView('forgot'));
    bindClick('ww-show-login-from-register', () => showView('login'));
    bindClick('ww-show-login-from-forgot', () => showView('login'));
    bindClick('ww-show-login-from-2fa', () => showView('login'));

    function bindClick(id, handler) {
        const el = document.getElementById(id);
        if (el) el.addEventListener('click', function (e) { e.preventDefault(); handler(); });
    }

    // ===== Password visibility toggles =====
    // Same affordance as the React (.ww-password-toggle) and Blazor (.password-toggle) components.
    // type="button" without data-ww-submit, so wildwood-forms.js never treats one as the submitter;
    // flipping type= leaves constraint validation and autocomplete untouched.
    component.querySelectorAll('[data-ww-password-toggle]').forEach(function (button) {
        button.addEventListener('click', function (e) {
            e.preventDefault();
            const input = document.getElementById(button.getAttribute('data-ww-password-toggle'));
            if (!input) return;
            const reveal = input.type === 'password';
            input.type = reveal ? 'text' : 'password';
            button.setAttribute('aria-pressed', reveal ? 'true' : 'false');
            button.setAttribute('aria-label', reveal ? 'Hide password' : 'Show password');
        });
    });

    // ===== Message display =====
    function showMessage(text, type) {
        messageEl.textContent = text;
        messageEl.className = 'ww-alert ww-alert-' + type;
        messageEl.style.display = 'block';
    }

    // Absent from a host's older copy of the markup.
    const passkeyNote = component.querySelector('[data-ww-passkey-note="unfinished"]');

    function hideMessage() {
        messageEl.style.display = 'none';
        if (passkeyNote) passkeyNote.hidden = true;
    }

    // ===== Loading state =====
    function setLoading(button, loading) {
        const textEl = button.querySelector('.ww-btn-text');
        const spinnerEl = button.querySelector('.ww-btn-spinner');
        if (textEl) textEl.style.display = loading ? 'none' : 'inline';
        if (spinnerEl) spinnerEl.style.display = loading ? 'inline' : 'none';
        button.disabled = loading;
    }

    // ===== Form helpers =====
    // The containers below are <form> elements everywhere except classic WebForms, where
    // a nested form is illegal and they render as <div data-ww-form>. wildwood-forms.js,
    // when the page loads it, provides the submit/validate semantics a form would have.
    // Without it these fall through to the native calls, unchanged.
    function bindSubmit(container, handler) {
        if (window.WildwoodForms) {
            window.WildwoodForms.onSubmit(container, handler);
        } else {
            container.addEventListener('submit', handler);
        }
    }

    function validateForm(form) {
        var valid = window.WildwoodForms
            ? window.WildwoodForms.checkValidity(form)
            : form.checkValidity();

        if (!valid) {
            form.classList.add('was-validated');
            return false;
        }
        return true;
    }

    // ===== API calls =====
    async function postJson(endpoint, data) {
        let response;
        try {
            response = await fetch(proxyUrl + endpoint, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(data)
            });
        } catch (networkError) {
            throw new Error('Unable to reach authentication service. Please check your connection.');
        }

        if (!response.ok) {
            if (response.status >= 500) {
                throw new Error('Authentication service is temporarily unavailable. Please try again in a moment.');
            }
            throw new Error('Request failed. Please try again.');
        }

        return await response.json();
    }

    // ===== Post-credential routing =====
    // Login and two-factor verification both land here, because both can come back needing a
    // forced password change: a temporary password with 2FA enabled surfaces the flag only after
    // the code is verified. Handling it in one place is what keeps the two paths in step.
    //
    // The order matters. requiresTwoFactor is checked first because that sign-in is not finished
    // and no token exists yet; requiresPasswordReset carries a real token and must be dealt with
    // before success, or the user is signed in without ever changing the temporary password.
    // requiresTwoFactorEnrollment comes before the reset: its token is restricted to enrollment,
    // so the API would refuse the reset call with it. Once enrollment is lifted, the proxy's
    // completion answer comes back through here and the reset (if still due) follows.
    function routeAuthResult(result) {
        if (result.requiresTwoFactor) {
            twoFactorSessionId = result.twoFactorSessionId;
            showView('twoFactor');
            return;
        }

        if (result.requiresTwoFactorEnrollment) {
            showView('enroll');
            if (result.message) showMessage(result.message, 'danger');
            return;
        }

        if (result.requiresPasswordReset) {
            showView('reset');
            return;
        }

        if (result.success) {
            window.location.href = result.redirectUrl || returnUrl;
            return;
        }

        showMessage(result.message || 'Sign-in failed', 'danger');
    }

    // ===== Login form =====
    const loginForm = document.getElementById('ww-login-form');
    if (loginForm) {
        bindSubmit(loginForm, async function (e) {
            e.preventDefault();
            if (!validateForm(loginForm)) return;

            const btn = document.getElementById('ww-login-submit');
            setLoading(btn, true);
            hideMessage();

            try {
                pendingUsername = document.getElementById('ww-login-username').value;

                const result = await postJson('/login', {
                    username: pendingUsername,
                    password: document.getElementById('ww-login-password').value,
                    rememberMe: document.getElementById('ww-login-remember').checked,
                    returnUrl: returnUrl
                });

                routeAuthResult(result);
            } catch (err) {
                showMessage(err.message || 'An error occurred. Please try again.', 'danger');
            } finally {
                setLoading(btn, false);
            }
        });
    }

    // ===== Passkey sign-in =====
    // The server renders the button (hidden) only when the host allows it and passkeys are
    // enabled for the app; it is shown here only when the browser can run WebAuthn. The
    // ceremony is the authenticate half of the Blazor package's webauthn.js: the proxy hands back
    // the API's options, the browser signs the challenge, and the assertion goes back through
    // the proxy, whose answer is routed like a password sign-in's (two-factor, forced reset,
    // required enrollment).
    const passkeyGroup = document.getElementById('ww-passkey-signin-group');
    const passkeyButton = document.getElementById('ww-passkey-signin');

    function base64UrlToBuffer(value) {
        let base64 = String(value).replace(/-/g, '+').replace(/_/g, '/');
        while (base64.length % 4 !== 0) base64 += '=';
        const binary = atob(base64);
        const bytes = new Uint8Array(binary.length);
        for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
        return bytes.buffer;
    }

    function bufferToBase64Url(buffer) {
        const bytes = new Uint8Array(buffer);
        let binary = '';
        for (let i = 0; i < bytes.byteLength; i++) binary += String.fromCharCode(bytes[i]);
        return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
    }

    async function getPasskeyAssertion(options) {
        const publicKey = {
            challenge: base64UrlToBuffer(options.challenge),
            rpId: options.rpId,
            timeout: options.timeout || 60000,
            userVerification: options.userVerification || 'preferred',
            allowCredentials: options.allowCredentials ? options.allowCredentials.map(function (c) {
                return { type: c.type, id: base64UrlToBuffer(c.id), transports: c.transports };
            }) : undefined
        };
        const assertion = await navigator.credentials.get({ publicKey: publicKey });
        if (!assertion) {
            const cancelled = new Error('Passkey sign-in was cancelled.');
            cancelled.name = 'NotAllowedError';
            throw cancelled;
        }
        const response = assertion.response;
        return {
            id: bufferToBase64Url(assertion.rawId),
            rawId: bufferToBase64Url(assertion.rawId),
            type: assertion.type,
            response: {
                clientDataJSON: bufferToBase64Url(response.clientDataJSON),
                authenticatorData: bufferToBase64Url(response.authenticatorData),
                signature: bufferToBase64Url(response.signature),
                userHandle: response.userHandle ? bufferToBase64Url(response.userHandle) : null
            }
        };
    }

    if (passkeyGroup && passkeyButton && typeof window.PublicKeyCredential === 'function'
        && navigator.credentials && typeof navigator.credentials.get === 'function') {
        passkeyGroup.hidden = false;

        passkeyButton.addEventListener('click', async function (e) {
            e.preventDefault();
            setLoading(passkeyButton, true);
            hideMessage();
            // A name typed into an earlier password attempt is not who this sign-in is for.
            pendingUsername = null;

            try {
                const started = await postJson('/passkey-options', {});
                if (!started.success || !started.options) {
                    showMessage(started.message || 'Passkey sign-in is not available right now.', 'danger');
                    return;
                }

                let credential;
                try {
                    credential = await getPasskeyAssertion(started.options);
                } catch (ceremonyError) {
                    // The user dismissed the prompt (or it timed out): nothing failed, so no error. A device
                    // with no passkey for the site only offers phones and security keys, so say how to add one.
                    if (ceremonyError && (ceremonyError.name === 'NotAllowedError' || ceremonyError.name === 'AbortError')) {
                        if (passkeyNote) passkeyNote.hidden = false;
                        return;
                    }
                    throw ceremonyError;
                }

                const result = await postJson('/passkey-verify', {
                    credential: credential,
                    sessionId: started.options.sessionId || null,
                    returnUrl: returnUrl
                });
                routeAuthResult(result);
            } catch (err) {
                showMessage(err.message || 'Passkey sign-in failed. Please try again.', 'danger');
            } finally {
                setLoading(passkeyButton, false);
            }
        });
    }

    // ===== Register form =====
    const registerForm = document.getElementById('ww-register-form');
    if (registerForm) {
        bindSubmit(registerForm, async function (e) {
            e.preventDefault();

            const password = document.getElementById('ww-reg-password').value;
            const confirm = document.getElementById('ww-reg-confirm').value;
            if (password !== confirm) {
                document.getElementById('ww-reg-confirm').setCustomValidity('Passwords must match');
            } else {
                document.getElementById('ww-reg-confirm').setCustomValidity('');
            }

            if (!validateForm(registerForm)) return;

            const btn = document.getElementById('ww-register-submit');
            setLoading(btn, true);
            hideMessage();

            try {
                const result = await postJson('/register', {
                    email: document.getElementById('ww-reg-email').value,
                    firstName: document.getElementById('ww-reg-firstname').value,
                    lastName: document.getElementById('ww-reg-lastname').value,
                    password: password,
                    confirmPassword: confirm,
                    returnUrl: returnUrl,
                    // Campaign Attribution payload, when the page loads attribution.js.
                    attribution: window.wildwoodAttribution ? window.wildwoodAttribution.getForRegistration() : null
                });

                if (result.success) {
                    // The signup carried the campaign tags; drop them before leaving the page.
                    if (window.wildwoodAttribution) window.wildwoodAttribution.clear();
                    window.location.href = result.redirectUrl || returnUrl;
                } else {
                    showMessage(result.message || 'Registration failed', 'danger');
                }
            } catch (err) {
                showMessage(err.message || 'An error occurred. Please try again.', 'danger');
            } finally {
                setLoading(btn, false);
            }
        });
    }

    // ===== Forgot password form =====
    const forgotForm = document.getElementById('ww-forgot-form');
    if (forgotForm) {
        bindSubmit(forgotForm, async function (e) {
            e.preventDefault();
            if (!validateForm(forgotForm)) return;

            const btn = document.getElementById('ww-forgot-submit');
            setLoading(btn, true);
            hideMessage();

            try {
                const result = await postJson('/forgot-password', {
                    email: document.getElementById('ww-forgot-email').value
                });

                showMessage(result.message || 'If an account with that email exists, a reset link has been sent.', 'success');
            } catch (err) {
                showMessage(err.message || 'An error occurred. Please try again.', 'danger');
            } finally {
                setLoading(btn, false);
            }
        });
    }

    // ===== Two-factor form =====
    const twoFactorForm = document.getElementById('ww-2fa-form');
    if (twoFactorForm) {
        bindSubmit(twoFactorForm, async function (e) {
            e.preventDefault();
            if (!validateForm(twoFactorForm)) return;

            const btn = document.getElementById('ww-2fa-submit');
            setLoading(btn, true);
            hideMessage();

            try {
                const result = await postJson('/two-factor-verify', {
                    code: document.getElementById('ww-2fa-code').value,
                    sessionId: twoFactorSessionId,
                    rememberDevice: document.getElementById('ww-2fa-remember').checked,
                    returnUrl: returnUrl
                });

                // Not a plain success check: a temporary password combined with 2FA only
                // surfaces requiresPasswordReset once the code has been verified.
                routeAuthResult(result);
            } catch (err) {
                showMessage(err.message || 'An error occurred. Please try again.', 'danger');
            } finally {
                setLoading(btn, false);
            }
        });
    }

    // ===== Two-factor enrollment required =====
    // Reached only from routeAuthResult. The proxy holds a token restricted to enrollment; once
    // the user has set up a method, Continue asks it to refresh that session and finish the
    // sign-in it withheld. Its answer is routed like a login's, so a still-restricted session
    // stays here with the reason, and a pending forced reset follows on.
    bindClick('ww-enroll-continue', async function () {
        const btn = document.getElementById('ww-enroll-continue');
        setLoading(btn, true);
        hideMessage();
        try {
            const result = await postJson('/two-factor-enrollment-complete', {
                username: pendingUsername,
                returnUrl: returnUrl
            });
            routeAuthResult(result);
        } catch (err) {
            showMessage(err.message || 'An error occurred. Please try again.', 'danger');
        } finally {
            setLoading(btn, false);
        }
    });

    // ===== Forced password reset =====
    // Reached only from routeAuthResult, never from a navigation link: the user signed in with a
    // temporary password and cannot proceed until it is replaced. The credentials are already
    // authenticated at this point, so the server holds a real token and the reset call it makes
    // is an authenticated one.
    const resetForm = document.getElementById('ww-reset-form');
    if (resetForm) {
        bindSubmit(resetForm, async function (e) {
            e.preventDefault();

            const passwordEl = document.getElementById('ww-reset-password');
            const confirmEl = document.getElementById('ww-reset-confirm');
            confirmEl.setCustomValidity(passwordEl.value !== confirmEl.value ? 'Passwords must match' : '');

            if (!validateForm(resetForm)) return;

            const btn = document.getElementById('ww-reset-submit');
            setLoading(btn, true);
            hideMessage();

            try {
                const result = await postJson('/reset-password', {
                    username: pendingUsername,
                    newPassword: passwordEl.value,
                    confirmPassword: confirmEl.value,
                    returnUrl: returnUrl
                });

                if (result.success) {
                    window.location.href = result.redirectUrl || returnUrl;
                } else {
                    showMessage(result.message || 'Password reset failed', 'danger');
                }
            } catch (err) {
                showMessage(err.message || 'An error occurred. Please try again.', 'danger');
            } finally {
                setLoading(btn, false);
            }
        });
    }
})();
