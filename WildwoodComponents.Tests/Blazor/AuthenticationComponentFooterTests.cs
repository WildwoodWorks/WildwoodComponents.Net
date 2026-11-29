using System.Reflection;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using WildwoodComponents.Blazor.Components.Authentication;
using WildwoodComponents.Blazor.Extensions;
using WildwoodComponents.Blazor.Models;
using WildwoodComponents.Blazor.Services;
using WildwoodComponents.Shared.Models;

namespace WildwoodComponents.Tests.Blazor;

/// <summary>
/// The login footer must not flash "Unable to load authentication configuration." while the
/// configuration is still on its way. Reproduces the Blazor Server gap: the base component awaits
/// the theme service before the fetch starts, and the component renders at that await.
/// </summary>
public class AuthenticationComponentFooterTests : IDisposable
{
    private const string UnableToLoad = "Unable to load authentication configuration.";
    private const string LoadingText = "Loading authentication configuration...";
    private const string SignUp = "Sign up";
    private const string Disabled = "Registration is currently disabled for this application.";

    private readonly BunitContext _ctx = new();
    private readonly ServiceFake _auth;
    private readonly ServiceFake _theme;

    public AuthenticationComponentFooterTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var auth = ServiceFake.Create<IAuthenticationService>(out _auth);
        var theme = ServiceFake.Create<IComponentThemeService>(out _theme);
        var captcha = ServiceFake.Create<ICaptchaService>(out _);
        var storage = ServiceFake.Create<ILocalStorageService>(out _);
        var disclaimers = ServiceFake.Create<IDisclaimerService>(out _);

        _theme.Handle("GetCurrentThemeAsync", _ => Task.FromResult(new ComponentTheme()));
        _auth.Handle("GetAvailableProvidersAsync", _ => Task.FromResult<List<AuthProvider>>(new List<AuthProvider>()));

        _ctx.Services.AddSingleton(auth);
        _ctx.Services.AddSingleton(theme);
        _ctx.Services.AddSingleton(captcha);
        _ctx.Services.AddSingleton(storage);
        _ctx.Services.AddSingleton(disclaimers);
        _ctx.Services.AddSingleton(new WildwoodComponentsOptions { BaseUrl = "https://unit.test" });
        _ctx.Services.AddLogging();
        _ctx.Services.AddHttpClient();
    }

    public void Dispose() => _ctx.Dispose();

    private static AuthenticationConfiguration Config(bool registration) => new()
    {
        IsEnabled = true,
        AllowLocalAuth = true,
        AllowOpenRegistration = registration,
        AllowTokenRegistration = false,
    };

    private IRenderedComponent<AuthenticationComponent> Render() =>
        _ctx.Render<AuthenticationComponent>(p => p.Add(c => c.AppId, "app-1"));

    private static string Footer(IRenderedComponent<AuthenticationComponent> cut) =>
        cut.Find(".auth-footer").TextContent;

    [Fact]
    public void Before_the_load_completes_the_footer_shows_the_spinner_not_the_failure()
    {
        // The theme service has not answered, so the fetch has not even started: the render the
        // interactive circuit produced in the bug report.
        var theme = new TaskCompletionSource<ComponentTheme>();
        _theme.Handle("GetCurrentThemeAsync", _ => theme.Task);

        var cut = Render();

        Assert.Contains(LoadingText, Footer(cut));
        Assert.DoesNotContain(UnableToLoad, Footer(cut));
    }

    [Fact]
    public void While_the_fetch_is_in_flight_the_footer_shows_the_spinner()
    {
        var config = new TaskCompletionSource<AuthenticationConfiguration?>();
        _auth.Handle("GetAuthenticationConfigurationAsync", _ => config.Task);

        var cut = Render();

        cut.WaitForAssertion(() => Assert.Contains(LoadingText, Footer(cut)));
        Assert.DoesNotContain(UnableToLoad, Footer(cut));

        config.SetResult(Config(registration: true));
        cut.WaitForAssertion(() => Assert.Contains(SignUp, Footer(cut)));
        Assert.DoesNotContain(UnableToLoad, Footer(cut));
    }

    [Fact]
    public void A_loaded_configuration_allowing_registration_shows_sign_up()
    {
        _auth.Handle("GetAuthenticationConfigurationAsync", _ => Task.FromResult<AuthenticationConfiguration?>(Config(registration: true)));

        var cut = Render();

        cut.WaitForAssertion(() => Assert.Contains(SignUp, Footer(cut)));
        Assert.DoesNotContain(UnableToLoad, Footer(cut));
        Assert.DoesNotContain(LoadingText, Footer(cut));
    }

    [Fact]
    public void A_loaded_configuration_without_registration_shows_registration_disabled()
    {
        _auth.Handle("GetAuthenticationConfigurationAsync", _ => Task.FromResult<AuthenticationConfiguration?>(Config(registration: false)));

        var cut = Render();

        cut.WaitForAssertion(() => Assert.Contains(Disabled, Footer(cut)));
        Assert.DoesNotContain(UnableToLoad, Footer(cut));
    }

    [Fact]
    public void A_load_that_returns_nothing_shows_unable_to_load()
    {
        _auth.Handle("GetAuthenticationConfigurationAsync", _ => Task.FromResult<AuthenticationConfiguration?>(null));

        var cut = Render();

        cut.WaitForAssertion(() => Assert.Contains(UnableToLoad, Footer(cut)));
        Assert.DoesNotContain(LoadingText, Footer(cut));
    }

    [Fact]
    public void A_load_that_throws_shows_unable_to_load()
    {
        _auth.Handle("GetAuthenticationConfigurationAsync",
            _ => Task.FromException<AuthenticationConfiguration?>(new HttpRequestException("boom")));

        var cut = Render();

        cut.WaitForAssertion(() => Assert.Contains(UnableToLoad, Footer(cut)));
        Assert.DoesNotContain(LoadingText, Footer(cut));
    }

    [Fact]
    public void An_initialization_that_aborts_before_the_load_shows_unable_to_load_not_a_spinner_forever()
    {
        _theme.Handle("GetCurrentThemeAsync", _ => Task.FromException<ComponentTheme>(new InvalidOperationException("theme")));

        var cut = Render();

        cut.WaitForAssertion(() => Assert.Contains(UnableToLoad, Footer(cut)));
    }
}

/// <summary>
/// A minimal interface fake: methods with a registered handler run it; everything else returns a
/// completed task / default value, and events are accepted and ignored. Keeps the test free of a
/// mocking library and of hand-written implementations of the large service interfaces.
/// </summary>
public class ServiceFake : DispatchProxy
{
    private readonly Dictionary<string, Func<object?[]?, object?>> _handlers = new();

    public void Handle(string methodName, Func<object?[]?, object?> handler) => _handlers[methodName] = handler;

    public static T Create<T>(out ServiceFake fake) where T : class
    {
        var proxy = Create<T, ServiceFake>();
        fake = (ServiceFake)(object)proxy;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod == null) return null;
        if (_handlers.TryGetValue(targetMethod.Name, out var handler)) return handler(args);

        var returnType = targetMethod.ReturnType;
        if (returnType == typeof(void)) return null;
        if (returnType == typeof(Task)) return Task.CompletedTask;
        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
        {
            var resultType = returnType.GetGenericArguments()[0];
            var value = resultType.IsValueType ? Activator.CreateInstance(resultType) : null;
            var fromResult = typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(resultType);
            return fromResult.Invoke(null, new[] { value });
        }
        return returnType.IsValueType ? Activator.CreateInstance(returnType) : null;
    }
}
