using System.Text.Json;
using WildwoodComponents.Shared.Utilities;

namespace WildwoodComponents.Tests.Shared;

/// <summary>
/// The passkey sign-in pieces Razor and WebForms share: the show rule, the Passkey provider
/// filter, and the api/webauthn/authenticate body built from the browser's assertion.
/// </summary>
public class PasskeySignInTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    private const string Assertion = """
        {"id":"cred-1","rawId":"raw-1","type":"public-key",
         "response":{"clientDataJSON":"cd","authenticatorData":"ad","signature":"sig","userHandle":"uh"}}
        """;

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void Shows_the_button_only_when_allowed_and_enabled(bool show, bool enabled, bool expected)
    {
        Assert.Equal(expected, PasskeySignIn.ShouldShow(show, enabled));
    }

    [Theory]
    [InlineData("{\"enabled\":true}", true)]
    [InlineData("{\"Enabled\":true}", true)]
    [InlineData("{\"enabled\":false}", false)]
    [InlineData("{\"enabled\":\"true\"}", false)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("{}", false)]
    [InlineData("not json", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Reads_the_enabled_answer_the_api_sends(string? body, bool expected)
    {
        Assert.Equal(expected, PasskeySignIn.ParseEnabledResponse(body));
    }

    [Theory]
    [InlineData("{\"success\":true,\"userId\":\"user-1\"}", "user-1")]
    [InlineData("{\"UserId\":\"user-1\"}", "user-1")]
    [InlineData("{\"id\":\"user-1\"}", null)]
    [InlineData("not json", null)]
    [InlineData(null, null)]
    public void Reads_the_user_id_from_the_passkey_answer(string? body, string? expected)
    {
        Assert.Equal(expected, PasskeySignIn.ReadUserId(body));
    }

    [Theory]
    [InlineData("Passkey", true)]
    [InlineData("passkey", true)]
    [InlineData("Google", false)]
    [InlineData(null, false)]
    public void Recognises_the_passkey_provider(string? name, bool expected)
    {
        Assert.Equal(expected, PasskeySignIn.IsPasskeyProvider(name));
    }

    [Fact]
    public void Builds_the_verify_body_from_the_assertion()
    {
        var request = PasskeySignIn.BuildVerifyRequest("app-1", Json(Assertion), "session-1");

        Assert.NotNull(request);
        Assert.Equal("app-1", request!.AppId);
        Assert.Equal("session-1", request.SessionId);
        Assert.Equal("cred-1", request.Id);
        Assert.Equal("raw-1", request.RawId);
        Assert.Equal("public-key", request.Type);
        Assert.Equal("cd", request.Response.ClientDataJSON);
        Assert.Equal("ad", request.Response.AuthenticatorData);
        Assert.Equal("sig", request.Response.Signature);
        Assert.Equal("uh", request.Response.UserHandle);
    }

    [Fact]
    public void A_blank_session_id_is_sent_as_null_and_a_missing_raw_id_falls_back_to_the_id()
    {
        var request = PasskeySignIn.BuildVerifyRequest(
            "app-1",
            Json("""{"id":"cred-1","response":{"clientDataJSON":"cd","authenticatorData":"ad","signature":"sig"}}"""),
            "");

        Assert.NotNull(request);
        Assert.Null(request!.SessionId);
        Assert.Equal("cred-1", request.RawId);
        Assert.Null(request.Response.UserHandle);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"id":"cred-1"}""")]
    [InlineData("""{"id":"cred-1","response":{"clientDataJSON":"cd","authenticatorData":"ad"}}""")]
    [InlineData("""{"response":{"clientDataJSON":"cd","authenticatorData":"ad","signature":"sig"}}""")]
    [InlineData("""{"id":5,"response":{"clientDataJSON":"cd","authenticatorData":"ad","signature":"sig"}}""")]
    public void Refuses_a_malformed_assertion(string json)
    {
        Assert.Null(PasskeySignIn.BuildVerifyRequest("app-1", Json(json), "session-1"));
    }
}
