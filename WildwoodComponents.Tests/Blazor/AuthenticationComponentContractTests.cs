using System.Reflection;
using Microsoft.AspNetCore.Components;
using WildwoodComponents.Blazor.Components.Authentication;

namespace WildwoodComponents.Tests.Blazor;

/// <summary>
/// Pins the two AuthenticationComponent parameters that carry the React component's
/// <c>allowRegistration</c> / <c>onRegisterClick</c> contract. Both are reachable only through
/// reflection here (the markup lives in a .razor file with no bUnit renderer), so the test checks
/// what a consuming app depends on: the names, the exact types, and that Blazor will bind them.
/// A <c>bool</c> instead of <c>bool?</c> would silently lose the "leave the configuration in
/// charge" third state.
/// </summary>
public class AuthenticationComponentContractTests
{
    [Fact]
    public void AllowRegistration_is_a_nullable_bool_parameter()
    {
        var property = typeof(AuthenticationComponent).GetProperty("AllowRegistration");

        Assert.NotNull(property);
        Assert.NotNull(property!.GetCustomAttribute<ParameterAttribute>());
        Assert.Equal(typeof(bool?), property.PropertyType);
    }

    [Fact]
    public void OnRegisterClick_is_an_EventCallback_parameter()
    {
        var property = typeof(AuthenticationComponent).GetProperty("OnRegisterClick");

        Assert.NotNull(property);
        Assert.NotNull(property!.GetCustomAttribute<ParameterAttribute>());
        Assert.Equal(typeof(EventCallback), property.PropertyType);
    }

    [Fact]
    public void OnTwoFactorEnrollmentRequired_is_an_EventCallback_of_the_response()
    {
        var property = typeof(AuthenticationComponent).GetProperty("OnTwoFactorEnrollmentRequired");

        Assert.NotNull(property);
        Assert.NotNull(property!.GetCustomAttribute<ParameterAttribute>());
        Assert.Equal(typeof(EventCallback<WildwoodComponents.Blazor.Models.AuthenticationResponse>), property.PropertyType);
    }

    [Fact]
    public void OfferPasskeySetupOnSignup_is_a_bool_parameter_defaulting_to_true()
    {
        var property = typeof(AuthenticationComponent).GetProperty("OfferPasskeySetupOnSignup");

        Assert.NotNull(property);
        Assert.NotNull(property!.GetCustomAttribute<ParameterAttribute>());
        Assert.Equal(typeof(bool), property.PropertyType);

        var component = new AuthenticationComponent();
        Assert.True((bool)property.GetValue(component)!);
    }

    [Fact]
    public void AuthenticationResponse_reads_requiresTwoFactorEnrollment()
    {
        var response = System.Text.Json.JsonSerializer.Deserialize<WildwoodComponents.Blazor.Models.AuthenticationResponse>(
            """{"jwtToken":"t","requiresTwoFactorEnrollment":true}""",
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

        Assert.True(response!.RequiresTwoFactorEnrollment);
    }
}
