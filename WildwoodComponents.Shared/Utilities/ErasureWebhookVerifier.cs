using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace WildwoodComponents.Shared.Utilities;

/// <summary>
/// Verifies Wildwood's signed <c>user.erased</c> webhook in an app's own .NET backend.
///
/// <para>Wildwood sends four headers: <c>X-Wildwood-Event: user.erased</c>,
/// <c>X-Wildwood-Delivery</c>, <c>X-Wildwood-Timestamp</c> (unix seconds) and
/// <c>X-Wildwood-Signature: sha256=&lt;lowercase hex&gt;</c>, the HMAC-SHA256 of
/// <c>"{timestamp}.{raw body}"</c> keyed with the app's erasure webhook secret (from
/// WildwoodAdmin, app, Account Deletion). Verify against the RAW request body, before any JSON
/// parsing, and reject timestamps more than five minutes away from now.</para>
///
/// <code>
/// // ASP.NET Core minimal API
/// app.MapPost("/api/webhooks/wildwood/user-erased", async (HttpRequest req, IConfiguration cfg) =>
/// {
///     using var reader = new StreamReader(req.Body);
///     var body = await reader.ReadToEndAsync();
///     if (!ErasureWebhookVerifier.Verify(cfg["Wildwood:ErasureWebhookSecret"]!,
///             req.Headers["X-Wildwood-Timestamp"], body, req.Headers["X-Wildwood-Signature"]))
///         return Results.Unauthorized();
///     var evt = JsonSerializer.Deserialize&lt;ErasureWebhookEvent&gt;(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
///     if (!evt.Test) { /* delete this app's data for evt.UserId, idempotent on evt.EventId */ }
///     return Results.Ok();
/// });
/// </code>
/// </summary>
public static class ErasureWebhookVerifier
{
    public const string EventHeader = "X-Wildwood-Event";
    public const string DeliveryHeader = "X-Wildwood-Delivery";
    public const string TimestampHeader = "X-Wildwood-Timestamp";
    public const string SignatureHeader = "X-Wildwood-Signature";
    public const string EventName = "user.erased";

    /// <summary>How far the timestamp may be from now. Retried deliveries are re-signed at send time.</summary>
    public static readonly TimeSpan DefaultTolerance = TimeSpan.FromMinutes(5);

    /// <summary>
    /// True when <paramref name="signatureHeader"/> is the correct signature of
    /// <paramref name="rawBody"/> at <paramref name="timestampHeader"/> and that timestamp is within
    /// the tolerance of now. Compares in constant time.
    /// </summary>
    public static bool Verify(string secret, string? timestampHeader, string rawBody, string? signatureHeader)
        => Verify(secret, timestampHeader, rawBody, signatureHeader, DateTimeOffset.UtcNow, DefaultTolerance);

    public static bool Verify(string secret, string? timestampHeader, string rawBody, string? signatureHeader,
        DateTimeOffset now, TimeSpan tolerance)
    {
        if (secret is null || secret.Length == 0 || signatureHeader is null || signatureHeader.Length == 0)
            return false;
        if (!long.TryParse(timestampHeader, NumberStyles.Integer, CultureInfo.InvariantCulture, out var timestamp))
            return false;

        var age = now.ToUnixTimeSeconds() - timestamp;
        if (Math.Abs((double)age) > tolerance.TotalSeconds)
            return false;

        var expected = Encoding.UTF8.GetBytes(Sign(secret, timestamp, rawBody ?? string.Empty));
        var provided = Encoding.UTF8.GetBytes(signatureHeader.Trim());
        return FixedTimeEquals(expected, provided);
    }

    /// <summary><c>sha256=</c> + lowercase hex HMAC-SHA256 of <c>"{timestamp}.{body}"</c>.</summary>
    public static string Sign(string secret, long unixTimestamp, string rawBody)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var mac = hmac.ComputeHash(Encoding.UTF8.GetBytes(unixTimestamp.ToString(CultureInfo.InvariantCulture) + "." + rawBody));
        var hex = new StringBuilder("sha256=", 7 + mac.Length * 2);
        foreach (var b in mac)
            hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        return hex.ToString();
    }

    // CryptographicOperations.FixedTimeEquals is not on netstandard2.0 (the WebForms leg).
    private static bool FixedTimeEquals(byte[] a, byte[] b)
    {
        if (a.Length != b.Length)
            return false;
        var diff = 0;
        for (var i = 0; i < a.Length; i++)
            diff |= a[i] ^ b[i];
        return diff == 0;
    }
}
