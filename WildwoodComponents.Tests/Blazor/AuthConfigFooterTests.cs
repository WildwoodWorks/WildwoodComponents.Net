using WildwoodComponents.Blazor.Components.Authentication;

namespace WildwoodComponents.Tests.Blazor;

/// <summary>
/// Pins the login footer's registration line: the failure text appears only once the
/// authentication-configuration load has actually failed, never while it has not finished.
/// </summary>
/// <remarks>Theories take the state as an int: the enum is internal and xUnit theories are public.</remarks>
public class AuthConfigFooterTests
{
    [Theory]
    [InlineData((int)AuthConfigLoadState.NotStarted)]
    [InlineData((int)AuthConfigLoadState.Loading)]
    public void An_unsettled_load_shows_the_spinner_not_the_failure(int stateValue)
    {
        var state = (AuthConfigLoadState)stateValue;
        Assert.Equal(AuthFooterRegistrationState.Loading, AuthConfigFooter.Resolve(null, state, showRegistration: true));
    }

    [Theory]
    [InlineData((int)AuthConfigLoadState.Failed)]
    [InlineData((int)AuthConfigLoadState.NotRequested)]
    public void A_failed_or_impossible_load_shows_the_failure(int stateValue)
    {
        var state = (AuthConfigLoadState)stateValue;
        Assert.Equal(AuthFooterRegistrationState.LoadFailed, AuthConfigFooter.Resolve(null, state, showRegistration: true));
    }

    [Fact]
    public void A_loaded_configuration_decides_sign_up_or_disabled()
    {
        Assert.Equal(AuthFooterRegistrationState.SignUp, AuthConfigFooter.Resolve(null, AuthConfigLoadState.Loaded, showRegistration: true));
        Assert.Equal(AuthFooterRegistrationState.RegistrationDisabled, AuthConfigFooter.Resolve(null, AuthConfigLoadState.Loaded, showRegistration: false));
    }

    [Theory]
    [InlineData((int)AuthConfigLoadState.NotStarted)]
    [InlineData((int)AuthConfigLoadState.Loading)]
    [InlineData((int)AuthConfigLoadState.Loaded)]
    [InlineData((int)AuthConfigLoadState.Failed)]
    public void The_host_override_wins_regardless_of_the_load(int stateValue)
    {
        var state = (AuthConfigLoadState)stateValue;
        Assert.Equal(AuthFooterRegistrationState.Hidden, AuthConfigFooter.Resolve(false, state, showRegistration: true));
        // A host forcing sign-up on never waits for the configuration (unchanged behaviour).
        Assert.Equal(AuthFooterRegistrationState.SignUp, AuthConfigFooter.Resolve(true, state, showRegistration: true));
    }
}
