using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using WildwoodComponents.Razor.Services;
using WildwoodComponents.Tests.TestHelpers;

namespace WildwoodComponents.Tests.Razor;

/// <summary>
/// Razor passkey sign-in: the enabled check, the options hand-off, and a verify that stores the
/// tokens the way LoginAsync does so the proxy can finish the sign-in identically.
/// </summary>
public class WildwoodAuthServicePasskeySignInTests
{
    private const string Assertion = """
        {"id":"cred-1","rawId":"cred-1","type":"public-key",
         "response":{"clientDataJSON":"cd","authenticatorData":"ad","signature":"sig","userHandle":null}}
        """;

    private const string SignedIn =
        // WildwoodAPI's PasskeyAuthenticationResponse: userId, not the login answer's id.
        "{\"success\":true,\"userId\":\"user-1\",\"email\":\"a@b.test\",\"jwtToken\":\"jwt-access\",\"refreshToken\":\"refresh-1\"}";

    private static (WildwoodAuthService Service, FakeHttpMessageHandler Handler, FakeSessionManager Session) CreateService()
    {
        var handler = new FakeHttpMessageHandler();
        var session = new FakeSessionManager(null);
        var service = new WildwoodAuthService(
            handler.CreateClient("https://api.test/api/"), session, NullLogger<WildwoodAuthService>.Instance, "app-1");
        return (service, handler, session);
    }

    private static JsonElement Credential() => JsonDocument.Parse(Assertion).RootElement;

    [Theory]
    // What WildwoodAPI's WebAuthnController.IsPasskeyEnabled actually answers.
    [InlineData("{\"enabled\":true}", true)]
    [InlineData("{\"enabled\":false}", false)]
    [InlineData("true", true)]
    [InlineData("{}", false)]
    public async Task Reads_whether_passkeys_are_enabled(string body, bool expected)
    {
        var (service, handler, _) = CreateService();
        handler.WhenOk("webauthn/enabled/app-1", body);

        Assert.Equal(expected, await service.IsPasskeyEnabledAsync());
    }

    [Fact]
    public async Task A_failed_enabled_check_answers_false()
    {
        var (service, handler, _) = CreateService();
        handler.When("webauthn/enabled/app-1", HttpStatusCode.InternalServerError, "{}");

        Assert.False(await service.IsPasskeyEnabledAsync());
    }

    [Fact]
    public async Task Hands_back_the_options_unchanged()
    {
        var (service, handler, _) = CreateService();
        handler.WhenOk("webauthn/authenticate/options", """{"challenge":"c1","sessionId":"s1"}""");

        var options = await service.GetPasskeyAuthenticationOptionsAsync();

        Assert.Equal("""{"challenge":"c1","sessionId":"s1"}""", options);
        Assert.Contains("app-1", handler.Requests[0].Body);
    }

    [Fact]
    public async Task Options_that_fail_answer_null()
    {
        var (service, handler, _) = CreateService();
        handler.When("webauthn/authenticate/options", HttpStatusCode.BadRequest, """{"message":"no"}""");

        Assert.Null(await service.GetPasskeyAuthenticationOptionsAsync());
    }

    [Fact]
    public async Task A_verified_passkey_stores_the_tokens_like_a_login()
    {
        var (service, handler, session) = CreateService();
        handler.WhenOk("webauthn/authenticate", SignedIn);

        var result = await service.VerifyPasskeyAuthenticationAsync(Credential(), "s1");

        Assert.True(result.Succeeded);
        Assert.Equal("user-1", result.Response!.UserId);
        Assert.Equal("jwt-access", session.GetAccessToken());
        var body = handler.Requests[0].Body!;
        Assert.Contains("\"s1\"", body);
        Assert.Contains("cred-1", body);
    }

    [Fact]
    public async Task A_two_factor_challenge_stores_nothing()
    {
        var (service, handler, session) = CreateService();
        handler.WhenOk("webauthn/authenticate",
            "{\"jwtToken\":\"\",\"requiresTwoFactor\":true,\"twoFactorSessionId\":\"tfa-1\"}");

        var result = await service.VerifyPasskeyAuthenticationAsync(Credential(), "s1");

        Assert.True(result.Succeeded);
        Assert.True(result.Response!.RequiresTwoFactor);
        Assert.True(string.IsNullOrEmpty(session.GetAccessToken()));
    }

    [Fact]
    public async Task A_rejected_passkey_reports_the_message()
    {
        var (service, handler, session) = CreateService();
        handler.When("webauthn/authenticate", HttpStatusCode.Unauthorized, """{"message":"Passkey not recognised"}""");

        var result = await service.VerifyPasskeyAuthenticationAsync(Credential(), "s1");

        Assert.False(result.Succeeded);
        Assert.Equal("Passkey not recognised", result.ErrorMessage);
        Assert.True(string.IsNullOrEmpty(session.GetAccessToken()));
    }

    [Fact]
    public async Task A_malformed_assertion_is_refused_without_calling_the_api()
    {
        var (service, handler, _) = CreateService();

        var result = await service.VerifyPasskeyAuthenticationAsync(JsonDocument.Parse("{}").RootElement, "s1");

        Assert.False(result.Succeeded);
        Assert.Empty(handler.Requests);
    }
}
