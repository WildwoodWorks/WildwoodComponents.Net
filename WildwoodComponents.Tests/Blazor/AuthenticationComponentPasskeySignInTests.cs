using System.Text.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using WildwoodComponents.Blazor.Components.Authentication;
using WildwoodComponents.Blazor.Extensions;
using WildwoodComponents.Blazor.Models;
using WildwoodComponents.Blazor.Services;
using WildwoodComponents.Shared.Models;

namespace WildwoodComponents.Tests.Blazor;

/// <summary>
/// "Sign in with Passkey" on the Blazor login view. The button used to depend on the
/// authentication configuration having a DefaultProvider; it now follows the server's
/// passkeys-enabled answer, the same rule as React, React Native and Swift.
/// </summary>
public class AuthenticationComponentPasskeySignInTests : IDisposable
{
    private const string PasskeyButton = "[data-ww-passkey-signin]";

    private readonly BunitContext _ctx = new();
    private readonly ServiceFake _auth;
    private readonly ServiceFake _passkeys;

    public AuthenticationComponentPasskeySignInTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.JSInterop.Setup<bool>("webauthnIsSupported").SetResult(true);

        var auth = ServiceFake.Create<IAuthenticationService>(out _auth);
        var theme = ServiceFake.Create<IComponentThemeService>(out var themeFake);
        var passkeys = ServiceFake.Create<IPasskeyManagementService>(out _passkeys);
        var captcha = ServiceFake.Create<ICaptchaService>(out _);
        var storage = ServiceFake.Create<ILocalStorageService>(out _);
        var disclaimers = ServiceFake.Create<IDisclaimerService>(out _);

        themeFake.Handle("GetCurrentThemeAsync", _ => Task.FromResult(new ComponentTheme()));
        _auth.Handle("GetAvailableProvidersAsync", _ => Task.FromResult(new List<AuthProvider>()));
        // No DefaultProvider: the case that used to hide the button.
        _auth.Handle("GetAuthenticationConfigurationAsync", _ => Task.FromResult<AuthenticationConfiguration?>(new AuthenticationConfiguration
        {
            IsEnabled = true,
            AllowLocalAuth = true,
            AllowOpenRegistration = false,
        }));
        _passkeys.Handle("IsEnabledAsync", _ => Task.FromResult(true));

        _ctx.Services.AddSingleton(auth);
        _ctx.Services.AddSingleton(theme);
        _ctx.Services.AddSingleton(passkeys);
        _ctx.Services.AddSingleton(captcha);
        _ctx.Services.AddSingleton(storage);
        _ctx.Services.AddSingleton(disclaimers);
        _ctx.Services.AddSingleton(new WildwoodComponentsOptions { BaseUrl = "https://unit.test" });
        _ctx.Services.AddLogging();
        _ctx.Services.AddHttpClient();
    }

    public void Dispose() => _ctx.Dispose();

    private IRenderedComponent<AuthenticationComponent> Render(
        bool showPasskeySignIn = true,
        Action<AuthenticationResponse>? onSuccess = null) =>
        _ctx.Render<AuthenticationComponent>(p => p
            .Add(c => c.AppId, "app-1")
            .Add(c => c.ShowPasskeySignIn, showPasskeySignIn)
            .Add(c => c.OnAuthenticationSuccess, r => onSuccess?.Invoke(r)));

    private static AuthenticationResponse SignedIn() => new()
    {
        UserId = "user-1",
        Email = "pat@example.com",
        JwtToken = "header.e30.sig",
        RefreshToken = "refresh-1",
    };

    [Fact]
    public void Shows_the_button_when_passkeys_are_enabled_even_without_a_default_provider()
    {
        var cut = Render();

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(PasskeyButton)));
        Assert.Contains("Sign in with Passkey", cut.Find(PasskeyButton).TextContent);
        Assert.NotEmpty(cut.FindAll(".auth-divider"));
    }

    [Fact]
    public void Hides_the_button_and_the_divider_when_passkeys_are_disabled()
    {
        _passkeys.Handle("IsEnabledAsync", _ => Task.FromResult(false));

        var cut = Render();

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".auth-footer")));
        Assert.Empty(cut.FindAll(PasskeyButton));
        Assert.Empty(cut.FindAll(".auth-divider"));
    }

    [Fact]
    public void Hides_the_button_when_the_enabled_check_fails()
    {
        _passkeys.Handle("IsEnabledAsync", _ => Task.FromException<bool>(new HttpRequestException("offline")));

        var cut = Render();

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".auth-footer")));
        Assert.Empty(cut.FindAll(PasskeyButton));
    }

    [Fact]
    public void Hides_the_button_when_the_host_turns_it_off()
    {
        var cut = Render(showPasskeySignIn: false);

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".auth-footer")));
        Assert.Empty(cut.FindAll(PasskeyButton));
    }

    [Fact]
    public void Hides_the_button_when_the_browser_has_no_webauthn()
    {
        _ctx.JSInterop.Setup<bool>("webauthnIsSupported").SetResult(false);

        var cut = Render();

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".auth-footer")));
        Assert.Empty(cut.FindAll(PasskeyButton));
    }

    [Fact]
    public void Signs_in_with_a_passkey()
    {
        var successes = new List<AuthenticationResponse>();
        _auth.Handle("GetPasskeyAuthenticationOptionsAsync", _ => Task.FromResult<object>(new { challenge = "c1" }));
        _auth.Handle("VerifyPasskeyAuthenticationAsync", _ => Task.FromResult(SignedIn()));
        _ctx.JSInterop.Setup<JsonElement>("webauthnAuthenticate", _ => true)
            .SetResult(JsonDocument.Parse("""{"id":"cred-1"}""").RootElement);

        var cut = Render(onSuccess: successes.Add);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(PasskeyButton)));

        cut.Find(PasskeyButton).Click();

        cut.WaitForAssertion(() => Assert.Single(successes));
        Assert.Equal("user-1", successes[0].UserId);
    }

    [Fact]
    public void A_dismissed_prompt_shows_no_error_and_does_not_verify()
    {
        var verified = false;
        _auth.Handle("GetPasskeyAuthenticationOptionsAsync", _ => Task.FromResult<object>(new { challenge = "c1" }));
        _auth.Handle("VerifyPasskeyAuthenticationAsync", _ =>
        {
            verified = true;
            return Task.FromResult(SignedIn());
        });
        _ctx.JSInterop.Setup<JsonElement>("webauthnAuthenticate", _ => true)
            .SetException(new JSException("Authentication was cancelled or timed out."));

        var cut = Render();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(PasskeyButton)));

        cut.Find(PasskeyButton).Click();

        Assert.False(verified);
        Assert.Empty(cut.FindAll(".alert-danger"));
    }

    [Theory]
    [InlineData("Authentication was cancelled or timed out.", true)]
    [InlineData("AbortError: The operation was aborted.", true)]
    [InlineData("The operation was aborted.", true)]
    [InlineData("Security error during authentication.", false)]
    [InlineData(null, false)]
    public void Recognises_a_dismissed_prompt(string? message, bool expected)
    {
        Assert.Equal(expected, AuthenticationComponent.IsPasskeyCancellation(message));
    }
}
