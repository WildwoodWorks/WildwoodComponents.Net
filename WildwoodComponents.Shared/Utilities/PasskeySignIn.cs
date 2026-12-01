using System;
using System.Text.Json;

namespace WildwoodComponents.Shared.Utilities;

/// <summary>
/// Passkey sign-in for the server-rendered stacks (Razor and WebForms), which receive the
/// browser's WebAuthn assertion through their proxy and forward it to
/// <c>POST api/webauthn/authenticate</c>. One copy, so both send the same request Blazor and the
/// JS SDK send.
/// </summary>
public static class PasskeySignIn
{
    /// <summary>
    /// The login view shows "Sign in with Passkey" when the host has not turned it off and the
    /// server reports passkeys enabled for the app. (The browser's WebAuthn support is the third
    /// condition, checked by the page's script.) Same rule as JS <c>shouldShowPasskeySignIn</c>.
    /// </summary>
    public static bool ShouldShow(bool showParameter, bool appPasskeyEnabled) =>
        showParameter && appPasskeyEnabled;

    /// <summary>
    /// Reads the <c>GET api/webauthn/enabled/{appId}</c> answer. WildwoodAPI returns
    /// <c>{"enabled": true}</c>; a bare JSON <c>true</c> is accepted too, as Blazor's
    /// <c>PasskeyManagementService.IsEnabledAsync</c> does. Anything else, including a body that
    /// is not JSON, answers <c>false</c>.
    /// </summary>
    public static bool ParseEnabledResponse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var document = JsonDocument.Parse(json!);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.True) return true;
            if (root.ValueKind != JsonValueKind.Object) return false;

            foreach (var property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, "enabled", StringComparison.OrdinalIgnoreCase))
                {
                    return property.Value.ValueKind == JsonValueKind.True;
                }
            }
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// The user id from a <c>POST api/webauthn/authenticate</c> answer. WildwoodAPI's passkey
    /// response names it <c>userId</c>, where the login response the SDK model mirrors names it
    /// <c>id</c>, so a passkey answer deserialized as a login one would carry no user id.
    /// </summary>
    public static string? ReadUserId(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json!);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (string.Equals(property.Name, "userId", StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind == JsonValueKind.String)
                {
                    return property.Value.GetString();
                }
            }
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The server lists passkeys as a provider named <c>Passkey</c>. It is not an OAuth provider,
    /// so it never renders as a social sign-in link.
    /// </summary>
    public static bool IsPasskeyProvider(string? providerName) =>
        string.Equals(providerName, "Passkey", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Builds the <c>api/webauthn/authenticate</c> body from the assertion the browser produced
    /// (the WebAuthn credential JSON, binary fields base64url-encoded). Returns <c>null</c> when
    /// the credential is not that shape, so a malformed post is refused rather than forwarded.
    /// </summary>
    /// <param name="appId">The app the sign-in is for.</param>
    /// <param name="credential">The assertion as the browser posted it.</param>
    /// <param name="sessionId">
    /// The challenge session from the authentication options. The API verifies the assertion
    /// only against the challenge that session issued, so a forged id simply fails.
    /// </param>
    public static PasskeyVerifyRequest? BuildVerifyRequest(string appId, JsonElement credential, string? sessionId)
    {
        if (credential.ValueKind != JsonValueKind.Object) return null;
        if (!credential.TryGetProperty("response", out var response) || response.ValueKind != JsonValueKind.Object) return null;

        var id = ReadString(credential, "id");
        var clientData = ReadString(response, "clientDataJSON");
        var authenticatorData = ReadString(response, "authenticatorData");
        var signature = ReadString(response, "signature");
        if (id is null || clientData is null || authenticatorData is null || signature is null) return null;

        return new PasskeyVerifyRequest
        {
            AppId = appId,
            SessionId = string.IsNullOrEmpty(sessionId) ? null : sessionId,
            Id = id,
            RawId = ReadString(credential, "rawId") ?? id,
            Type = ReadString(credential, "type") ?? "public-key",
            Response = new PasskeyVerifyAssertion
            {
                ClientDataJSON = clientData,
                AuthenticatorData = authenticatorData,
                Signature = signature,
                UserHandle = ReadString(response, "userHandle"),
            },
        };
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}

/// <summary>The <c>api/webauthn/authenticate</c> request body (PascalCase on the wire).</summary>
public sealed class PasskeyVerifyRequest
{
    public string AppId { get; set; } = string.Empty;
    public string? SessionId { get; set; }
    public string Id { get; set; } = string.Empty;
    public string RawId { get; set; } = string.Empty;
    public string Type { get; set; } = "public-key";
    public PasskeyVerifyAssertion Response { get; set; } = new();
}

/// <summary>The assertion half of <see cref="PasskeyVerifyRequest"/>.</summary>
public sealed class PasskeyVerifyAssertion
{
    public string ClientDataJSON { get; set; } = string.Empty;
    public string AuthenticatorData { get; set; } = string.Empty;
    public string Signature { get; set; } = string.Empty;
    public string? UserHandle { get; set; }
}
