using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using WildwoodComponents.Blazor.Components.Authentication;
using WildwoodComponents.Blazor.Extensions;
using WildwoodComponents.Blazor.Models;
using WildwoodComponents.Blazor.Services;
using WildwoodComponents.Shared.Models;

namespace WildwoodComponents.Tests.Blazor;

/// <summary>
/// A Sign In submitted while the component was still initializing ran the login, and the next
/// initialization step (each one goes through ExecuteAsync, which clears the error) wiped the
/// failure message: the password emptied and nothing was shown. The button now stays disabled, and
/// a submit is ignored, until initialization has finished.
/// </summary>
public class AuthenticationComponentInitializationRaceTests : IDisposable
{
    private const string SubmitButton = "button[type=submit]";
    private const string BadCredentials = "Invalid username or password.";

    private readonly BunitContext _ctx = new();
    private readonly ServiceFake _auth;
    private readonly ServiceFake _theme;
    private readonly ServiceFake _passkeys;
    private int _loginCalls;

    public AuthenticationComponentInitializationRaceTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var auth = ServiceFake.Create<IAuthenticationService>(out _auth);
        var theme = ServiceFake.Create<IComponentThemeService>(out _theme);
        var passkeys = ServiceFake.Create<IPasskeyManagementService>(out _passkeys);
        var captcha = ServiceFake.Create<ICaptchaService>(out _);
        var storage = ServiceFake.Create<ILocalStorageService>(out _);
        var disclaimers = ServiceFake.Create<IDisclaimerService>(out _);

        _theme.Handle("GetCurrentThemeAsync", _ => Task.FromResult(new ComponentTheme()));
        _auth.Handle("GetAvailableProvidersAsync", _ => Task.FromResult(new List<AuthProvider>()));
        _auth.Handle("GetAuthenticationConfigurationAsync", _ => Task.FromResult<AuthenticationConfiguration?>(Config()));
        _auth.Handle("LoginAsync", _ =>
        {
            _loginCalls++;
            return Task.FromException<AuthenticationResponse>(new InvalidOperationException(BadCredentials));
        });
        _passkeys.Handle("IsEnabledAsync", _ => Task.FromResult(false));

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

    private static AuthenticationConfiguration Config() => new()
    {
        IsEnabled = true,
        AllowLocalAuth = true,
        AllowOpenRegistration = false,
    };

    private IRenderedComponent<AuthenticationComponent> Render() =>
        _ctx.Render<AuthenticationComponent>(p => p.Add(c => c.AppId, "app-1"));

    private static void FillCredentials(IRenderedComponent<AuthenticationComponent> cut)
    {
        cut.Find("#username").Change("pat");
        cut.Find("#password").Change("wrong-password");
    }

    private static bool IsDisabled(IRenderedComponent<AuthenticationComponent> cut) =>
        cut.Find(SubmitButton).HasAttribute("disabled");

    [Fact]
    public void Sign_in_is_disabled_and_ignored_until_initialization_finishes()
    {
        // The last initialization step (passkey availability) has not answered: the window in which
        // the reported click landed.
        var availability = new TaskCompletionSource<bool>();
        _passkeys.Handle("IsEnabledAsync", _ => availability.Task);

        var cut = Render();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#password")));

        Assert.True(IsDisabled(cut));

        // An Enter-key or programmatic submit bypasses the disabled button; it must do nothing.
        FillCredentials(cut);
        cut.Find("form").Submit();
        Assert.Equal(0, _loginCalls);
        Assert.Empty(cut.FindAll(".alert-danger"));

        availability.SetResult(false);

        cut.WaitForAssertion(() => Assert.False(IsDisabled(cut)));
        Assert.Contains("Sign In", cut.Find(SubmitButton).TextContent);

        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Equal(1, _loginCalls));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".auth-card .alert-danger")));
    }

    [Fact]
    public void A_failed_sign_in_after_initialization_keeps_its_error_visible()
    {
        var cut = Render();
        cut.WaitForAssertion(() => Assert.False(IsDisabled(cut)));

        FillCredentials(cut);
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".auth-card .alert-danger")));
        Assert.Equal(1, _loginCalls);

        // Nothing that runs later (a parent re-render, the button re-enabling) clears it.
        cut.Render();
        Assert.NotEmpty(cut.FindAll(".auth-card .alert-danger"));
        Assert.False(IsDisabled(cut));
        Assert.Equal(1, _loginCalls);
    }

    [Fact]
    public void A_failed_configuration_load_still_leaves_sign_in_usable()
    {
        _auth.Handle("GetAuthenticationConfigurationAsync",
            _ => Task.FromException<AuthenticationConfiguration?>(new HttpRequestException("offline")));

        var cut = Render();

        cut.WaitForAssertion(() => Assert.False(IsDisabled(cut)));
        FillCredentials(cut);
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Equal(1, _loginCalls));
    }

    [Fact]
    public void An_initialization_that_aborts_still_leaves_sign_in_usable()
    {
        // The theme service throws before OnComponentInitializedAsync runs at all.
        _theme.Handle("GetCurrentThemeAsync", _ => Task.FromException<ComponentTheme>(new InvalidOperationException("theme")));

        var cut = Render();

        cut.WaitForAssertion(() => Assert.False(IsDisabled(cut)));
        FillCredentials(cut);
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Equal(1, _loginCalls));
    }

    [Fact]
    public async Task The_prerendered_html_does_not_ship_a_disabled_sign_in_button()
    {
        // HtmlRenderer is the static renderer prerendering uses: it awaits OnInitializedAsync (here a
        // genuinely asynchronous configuration load) before producing HTML.
        _auth.Handle("GetAuthenticationConfigurationAsync", _ => DelayedConfig());

        IServiceCollection services = new ServiceCollection();
        foreach (var descriptor in _ctx.Services)
        {
            if (descriptor.ServiceType == typeof(IJSRuntime) || descriptor.ServiceType == typeof(NavigationManager))
            {
                continue;
            }
            services.Add(descriptor);
        }
        services.AddSingleton(ServiceFake.Create<IJSRuntime>(out _));
        services.AddSingleton<NavigationManager>(new PrerenderNavigationManager());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<AuthenticationComponent>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["AppId"] = "app-1" }));
            return output.ToHtmlString();
        });

        var start = html.IndexOf("<button type=\"submit\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "The login form's submit button was not rendered.");
        var tag = html.Substring(start, html.IndexOf('>', start) - start);
        Assert.DoesNotContain("disabled", tag);
    }

    private static async Task<AuthenticationConfiguration?> DelayedConfig()
    {
        await Task.Delay(20);
        return Config();
    }

    private sealed class PrerenderNavigationManager : NavigationManager
    {
        public PrerenderNavigationManager() => Initialize("https://unit.test/", "https://unit.test/login");
    }
}
