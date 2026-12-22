using WildwoodComponents.Shared.Utilities;

namespace WildwoodComponents.Tests.Shared;

/// <summary>
/// The receiving side of Wildwood's user.erased webhook. The golden value is the one WildwoodAPI's
/// own contract test pins (computed independently with PowerShell's HMACSHA256), so a .NET receiver
/// using this verifier accepts exactly what the platform sends.
/// </summary>
public class ErasureWebhookVerifierTests
{
    private const string Secret = "whsec_golden_secret";
    private const long Timestamp = 1766059200;
    private const string Body = "{\"event\":\"user.erased\",\"eventId\":\"rec-1\"}";
    private const string GoldenSignature = "sha256=85eee4ca5c740cdeeddf33c251d908d7e0f226051a3ac781fe5127bcc3390ef4";

    private static readonly DateTimeOffset At = DateTimeOffset.FromUnixTimeSeconds(Timestamp);

    [Fact]
    public void Sign_MatchesThePlatformsSignature()
    {
        Assert.Equal(GoldenSignature, ErasureWebhookVerifier.Sign(Secret, Timestamp, Body));
    }

    [Fact]
    public void Verify_AcceptsTheGenuineEvent()
    {
        Assert.True(ErasureWebhookVerifier.Verify(Secret, Timestamp.ToString(), Body, GoldenSignature,
            At.AddSeconds(30), ErasureWebhookVerifier.DefaultTolerance));
    }

    [Theory]
    [InlineData(301)]
    [InlineData(-301)]
    public void Verify_RejectsATimestampOutsideFiveMinutes(int offsetSeconds)
    {
        Assert.False(ErasureWebhookVerifier.Verify(Secret, Timestamp.ToString(), Body, GoldenSignature,
            At.AddSeconds(offsetSeconds), ErasureWebhookVerifier.DefaultTolerance));
    }

    [Fact]
    public void Verify_RejectsTamperingAndMissingParts()
    {
        var tolerance = ErasureWebhookVerifier.DefaultTolerance;
        Assert.False(ErasureWebhookVerifier.Verify(Secret, Timestamp.ToString(), Body.Replace("rec-1", "rec-2"), GoldenSignature, At, tolerance));
        Assert.False(ErasureWebhookVerifier.Verify("another-secret", Timestamp.ToString(), Body, GoldenSignature, At, tolerance));
        Assert.False(ErasureWebhookVerifier.Verify(Secret, null, Body, GoldenSignature, At, tolerance));
        Assert.False(ErasureWebhookVerifier.Verify(Secret, "not-a-number", Body, GoldenSignature, At, tolerance));
        Assert.False(ErasureWebhookVerifier.Verify(Secret, Timestamp.ToString(), Body, null, At, tolerance));
        Assert.False(ErasureWebhookVerifier.Verify("", Timestamp.ToString(), Body, GoldenSignature, At, tolerance));
    }
}
