using WildwoodComponents.Blazor.Components.Authentication;

namespace WildwoodComponents.Tests.Blazor;

/// <summary>
/// Pins when AuthenticationComponent offers the post-registration passkey step: all four
/// conditions must hold, so an existing user signing in, a host that opted out, a browser without
/// WebAuthn, or an app without passkeys never sees it.
/// </summary>
public class PasskeySignupStepTests
{
    [Fact]
    public void Offers_the_step_when_every_condition_holds()
    {
        Assert.True(PasskeySignupStep.ShouldOffer(isNewSignup: true, offerParameter: true, webAuthnSupported: true, appPasskeyEnabled: true));
    }

    [Theory]
    [InlineData(false, true, true, true)]   // an existing user signing in
    [InlineData(true, false, true, true)]   // host opted out
    [InlineData(true, true, false, true)]   // browser cannot create passkeys
    [InlineData(true, true, true, false)]   // passkeys disabled for the app
    [InlineData(false, false, false, false)]
    public void Skips_the_step_when_any_condition_fails(bool isNewSignup, bool offer, bool webAuthn, bool appEnabled)
    {
        Assert.False(PasskeySignupStep.ShouldOffer(isNewSignup, offer, webAuthn, appEnabled));
    }
}
