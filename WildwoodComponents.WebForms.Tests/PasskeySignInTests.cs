using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using WildwoodComponents.WebForms.Services;
using WildwoodComponents.WebForms.Session;
using WildwoodComponents.WebForms.Tests.TestHelpers;
using Xunit;

namespace WildwoodComponents.WebForms.Tests
{
    /// <summary>
    /// WebForms passkey sign-in: the same endpoints and storage rule as the Razor service, behind a
    /// separate interface so hosts with their own IWildwoodAuthService keep compiling.
    /// </summary>
    public class PasskeySignInTests
    {
        private const string Assertion =
            "{\"id\":\"cred-1\",\"rawId\":\"cred-1\",\"type\":\"public-key\"," +
            "\"response\":{\"clientDataJSON\":\"cd\",\"authenticatorData\":\"ad\",\"signature\":\"sig\",\"userHandle\":null}}";

        private const string SignedIn =
            "{\"success\":true,\"jwtToken\":\"jwt-access\",\"refreshToken\":\"jwt-refresh\",\"userId\":\"user-1\"," +
            "\"email\":\"a@b.test\"}";

        private static WildwoodAuthService Create(FakeHttpMessageHandler handler, out IWildwoodSessionManager session)
        {
            session = new WildwoodSessionManager(new InMemoryTokenStore());
            return new WildwoodAuthService(handler.CreateClient(), session, null, "app-1");
        }

        private static JsonElement Credential()
        {
            using (var document = JsonDocument.Parse(Assertion))
            {
                return document.RootElement.Clone();
            }
        }

        [Fact]
        public void The_shipped_auth_service_supports_passkey_sign_in()
        {
            IWildwoodSessionManager session;
            Assert.IsAssignableFrom<IWildwoodPasskeySignInService>(Create(new FakeHttpMessageHandler(), out session));
        }

        [Theory]
        // What WildwoodAPI's WebAuthnController.IsPasskeyEnabled actually answers.
        [InlineData("{\"enabled\":true}", true)]
        [InlineData("{\"enabled\":false}", false)]
        [InlineData("true", true)]
        public async Task Reads_whether_passkeys_are_enabled(string body, bool expected)
        {
            var handler = new FakeHttpMessageHandler().WhenOk("webauthn/enabled/app-1", body);
            IWildwoodSessionManager session;
            var service = Create(handler, out session);

            Assert.Equal(expected, await service.IsPasskeyEnabledAsync());
            Assert.Equal("https://api.example.test/api/webauthn/enabled/app-1", handler.Single("webauthn/enabled").Url);
        }

        [Fact]
        public async Task A_failed_enabled_check_answers_false()
        {
            var handler = new FakeHttpMessageHandler().When("webauthn/enabled/app-1", HttpStatusCode.InternalServerError, "{}");
            IWildwoodSessionManager session;
            var service = Create(handler, out session);

            Assert.False(await service.IsPasskeyEnabledAsync());
        }

        [Fact]
        public async Task Hands_back_the_options_unchanged()
        {
            var handler = new FakeHttpMessageHandler()
                .WhenOk("webauthn/authenticate/options", "{\"challenge\":\"c1\",\"sessionId\":\"s1\"}");
            IWildwoodSessionManager session;
            var service = Create(handler, out session);

            Assert.Equal("{\"challenge\":\"c1\",\"sessionId\":\"s1\"}", await service.GetPasskeyAuthenticationOptionsAsync());
            Assert.Equal(HttpMethod.Post, handler.Single("webauthn/authenticate/options").Method);
        }

        [Fact]
        public async Task A_verified_passkey_stores_the_tokens_like_a_login()
        {
            var handler = new FakeHttpMessageHandler().WhenOk("webauthn/authenticate", SignedIn);
            IWildwoodSessionManager session;
            var service = Create(handler, out session);

            var result = await service.VerifyPasskeyAuthenticationAsync(Credential(), "s1");

            Assert.True(result.Succeeded);
            Assert.Equal("user-1", result.Response!.UserId);
            Assert.Equal("jwt-access", session.GetAccessToken());
            Assert.Contains("\"s1\"", handler.Single("webauthn/authenticate").Body);
        }

        [Fact]
        public async Task A_two_factor_challenge_stores_nothing()
        {
            var handler = new FakeHttpMessageHandler().WhenOk("webauthn/authenticate",
                "{\"jwtToken\":\"\",\"requiresTwoFactor\":true,\"twoFactorSessionId\":\"tfa-1\"}");
            IWildwoodSessionManager session;
            var service = Create(handler, out session);

            var result = await service.VerifyPasskeyAuthenticationAsync(Credential(), "s1");

            Assert.True(result.Succeeded);
            Assert.True(result.Response!.RequiresTwoFactor);
            Assert.True(string.IsNullOrEmpty(session.GetAccessToken()));
        }

        [Fact]
        public async Task A_rejected_passkey_reports_the_message()
        {
            var handler = new FakeHttpMessageHandler()
                .When("webauthn/authenticate", HttpStatusCode.Unauthorized, "{\"message\":\"Passkey not recognised\"}");
            IWildwoodSessionManager session;
            var service = Create(handler, out session);

            var result = await service.VerifyPasskeyAuthenticationAsync(Credential(), "s1");

            Assert.False(result.Succeeded);
            Assert.Equal("Passkey not recognised", result.ErrorMessage);
        }
    }
}
