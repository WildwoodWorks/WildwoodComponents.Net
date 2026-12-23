// AccountDeletion ViewComponent: delete my account (GDPR Art. 17) and download my data (Art. 15/20),
// and the PendingDeletionBanner ViewComponent's "Keep my account" button.
// Talks only to the same-origin proxy (data-proxy-url, default /api/wildwood-account), which keeps
// the user's token on the server. API messages are written with textContent, never as HTML.
(function () {
    'use strict';

    var CONFIRM_WORD = 'DELETE';

    function call(proxy, method, path, body) {
        return fetch(proxy + path, {
            method: method,
            credentials: 'same-origin',
            headers: body ? { 'Content-Type': 'application/json' } : {},
            body: body ? JSON.stringify(body) : undefined
        }).then(function (r) {
            return r.text().then(function (t) {
                var data = {};
                try { data = t ? JSON.parse(t) : {}; } catch (e) { data = {}; }
                return { ok: r.ok, status: r.status, data: data };
            });
        }).catch(function () {
            return { ok: false, status: 0, data: { message: 'The service could not be reached. Try again shortly.' } };
        });
    }

    function messageOf(result, fallback) {
        return (result.data && (result.data.message || result.data.title)) || fallback;
    }

    function init(root) {
        if (root.__wwAccountDeletionReady) return;
        root.__wwAccountDeletionReady = true;

        var proxy = root.getAttribute('data-proxy-url') || '/api/wildwood-account';
        var signedOutUrl = root.getAttribute('data-signed-out-url') || '';
        var confirmation = root.getAttribute('data-confirmation') || 'password';
        var message = root.querySelector('[data-ww-account-message]');
        var q = function (sel) { return root.querySelector(sel); };

        function show(ok, text) {
            if (!message) return;
            message.style.display = '';
            message.className = 'ww-alert ' + (ok ? 'ww-alert-success' : 'ww-alert-danger');
            message.textContent = text;
        }

        function state(name) {
            ['ready', 'pending', 'scheduled', 'erased', 'disabled'].forEach(function (s) {
                var el = q('[data-ww-account-deletion-state="' + s + '"]');
                if (el) el.style.display = s === name ? '' : 'none';
            });
            // Signed out from here on, so a download could only be refused.
            var exportSection = q('[data-ww-account-export]');
            if (exportSection && (name === 'scheduled' || name === 'erased')) exportSection.style.display = 'none';
        }

        var password = q('[data-ww-account-deletion-password]');
        var code = q('[data-ww-account-deletion-code]');
        var confirmBox = q('[data-ww-account-deletion-confirm]');
        var submit = q('[data-ww-account-deletion-submit]');
        var codeSent = false;

        function canSubmit() {
            if (!confirmBox || confirmBox.value.trim() !== CONFIRM_WORD) return false;
            if (confirmation === 'password') return !!(password && password.value);
            if (confirmation === 'emailCode') return codeSent && !!(code && code.value.trim());
            return true;
        }
        function refresh() { if (submit) submit.disabled = !canSubmit(); }
        [password, code, confirmBox].forEach(function (el) { if (el) el.addEventListener('input', refresh); });

        var sendCode = q('[data-ww-account-deletion-send-code]');
        if (sendCode) {
            sendCode.addEventListener('click', function () {
                sendCode.disabled = true;
                call(proxy, 'POST', '/deletion/code').then(function (r) {
                    sendCode.disabled = false;
                    if (r.ok) {
                        codeSent = true;
                        sendCode.textContent = 'Send a new code';
                        var row = q('[data-ww-account-deletion-code-row]');
                        if (row) row.style.display = '';
                        show(true, "We've emailed you a code. It works for a few minutes.");
                    } else {
                        show(false, messageOf(r, 'The confirmation code could not be sent.'));
                    }
                    refresh();
                });
            });
        }

        if (submit) {
            submit.addEventListener('click', function () {
                if (!canSubmit()) return;
                submit.disabled = true;
                call(proxy, 'POST', '/deletion', {
                    password: password ? password.value : null,
                    emailCode: code ? code.value.trim() : null
                }).then(function (r) {
                    if (!r.ok) {
                        show(false, messageOf(r, 'Your account could not be deleted.'));
                        refresh();
                        return;
                    }
                    if (password) password.value = '';
                    if (confirmBox) confirmBox.value = '';
                    if (r.data.status === 'Completed') {
                        var ref = q('[data-ww-erasure-reference]');
                        if (ref) ref.textContent = r.data.erasureReference || '';
                        state('erased');
                    } else if (r.data.status === 'Processing') {
                        // Immediate erasure that hit a temporary problem: the platform retries it.
                        show(true, "Your account is being deleted. This can take a few minutes, and we'll email you when it's done.");
                        refresh();
                        return;
                    } else {
                        var when = q('[data-ww-scheduled-for]');
                        if (when && r.data.scheduledFor) when.textContent = new Date(r.data.scheduledFor).toLocaleDateString();
                        state('scheduled');
                        show(true, "Your account is scheduled for deletion. We've emailed you the details.");
                    }
                    root.dispatchEvent(new CustomEvent('ww-account-deletion', { bubbles: true, detail: r.data }));
                    if (signedOutUrl) setTimeout(function () { window.location.href = signedOutUrl; }, 4000);
                });
            });
        }

        var cancel = q('[data-ww-account-deletion-cancel]');
        if (cancel) {
            cancel.addEventListener('click', function () {
                cancel.disabled = true;
                call(proxy, 'DELETE', '/deletion').then(function (r) {
                    cancel.disabled = false;
                    if (r.ok) {
                        state(q('[data-ww-account-deletion-state="ready"]') ? 'ready' : 'disabled');
                        show(true, 'Your account will not be deleted.');
                        root.dispatchEvent(new CustomEvent('ww-account-deletion-cancelled', { bubbles: true }));
                    } else {
                        show(false, messageOf(r, 'The deletion could not be cancelled.'));
                    }
                });
            });
        }

        var exportButton = q('[data-ww-account-export-button]');
        if (exportButton) {
            exportButton.addEventListener('click', function () {
                exportButton.disabled = true;
                fetch(proxy + '/export', { credentials: 'same-origin' }).then(function (r) {
                    exportButton.disabled = false;
                    if (!r.ok) {
                        return r.json().catch(function () { return {}; }).then(function (d) {
                            show(false, (d && d.message) || 'Your data could not be downloaded.');
                        });
                    }
                    var name = 'account-export.json';
                    var cd = r.headers.get('Content-Disposition') || '';
                    var m = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(cd);
                    if (m) name = decodeURIComponent(m[1]);
                    return r.blob().then(function (blob) {
                        var url = URL.createObjectURL(blob);
                        var a = document.createElement('a');
                        a.href = url;
                        a.download = name;
                        document.body.appendChild(a);
                        a.click();
                        a.remove();
                        setTimeout(function () { URL.revokeObjectURL(url); }, 1000);
                    });
                });
            });
        }
    }

    function initBanner(banner) {
        if (banner.__wwPendingDeletionReady) return;
        banner.__wwPendingDeletionReady = true;

        var proxy = banner.getAttribute('data-proxy-url') || '/api/wildwood-account';
        var cancel = banner.querySelector('[data-ww-pending-deletion-cancel]');
        var error = banner.querySelector('[data-ww-pending-deletion-error]');
        if (!cancel) return;
        cancel.addEventListener('click', function () {
            cancel.disabled = true;
            if (error) error.hidden = true;
            call(proxy, 'DELETE', '/deletion').then(function (r) {
                cancel.disabled = false;
                if (r.ok) {
                    banner.dispatchEvent(new CustomEvent('ww-account-deletion-cancelled', { bubbles: true }));
                    banner.remove();
                } else if (error) {
                    error.textContent = messageOf(r, 'The deletion could not be cancelled.');
                    error.hidden = false;
                }
            });
        });
    }

    function initAll() {
        document.querySelectorAll('[data-ww-account-deletion]').forEach(init);
        document.querySelectorAll('[data-ww-pending-deletion]').forEach(initBanner);
    }

    if (typeof document !== 'undefined') {
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initAll);
        else initAll();
    }
})();
