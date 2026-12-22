using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using WildwoodComponents.Blazor.Services;
using WildwoodComponents.Tests.TestHelpers;

namespace WildwoodComponents.Tests.Blazor;

/// <summary>The api/account calls behind AccountDeletionComponent: paths, bodies, token, and errors.</summary>
public class AccountDeletionServiceTests
{
    private static (AccountDeletionService Service, FakeHttpMessageHandler Handler) Create(string baseUrl = "https://api.test/api")
    {
        var handler = new FakeHttpMessageHandler();
        var service = new AccountDeletionService(handler.CreateClient(), NullLogger<AccountDeletionService>.Instance);
        service.SetApiBaseUrl(baseUrl);
        service.SetAuthToken("jwt-1");
        return (service, handler);
    }

    [Fact]
    public async Task GetStatus_CallsTheAccountEndpoint_WithTheTokenOnTheRequest()
    {
        var (service, handler) = Create();
        handler.WhenOk("account/deletion", """{"enabled":true,"gracePeriodDays":7,"exportEnabled":true,"confirmation":"emailCode","pending":{"requestId":"r1","scheduledFor":"2026-12-25T00:00:00Z"}}""");

        var status = await service.GetStatusAsync();

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://api.test/api/account/deletion", request.Url);
        Assert.Equal("Bearer jwt-1", request.Authorization);
        Assert.Equal("emailCode", status.Confirmation);
        Assert.Equal("r1", status.Pending?.RequestId);
    }

    [Fact]
    public async Task RequestDeletion_PostsThePasswordAndCode()
    {
        var (service, handler) = Create();
        handler.WhenOk("account/deletion", """{"requestId":"r2","status":"Scheduled","scheduledFor":"2026-12-25T00:00:00Z"}""");

        var result = await service.RequestDeletionAsync("pw", null);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Contains("\"password\":\"pw\"", request.Body);
        Assert.Equal("r2", result.RequestId);
        Assert.False(result.IsCompleted);
    }

    [Fact]
    public async Task Cancel_IsADelete()
    {
        var (service, handler) = Create();
        handler.When("account/deletion", HttpStatusCode.NoContent, "");

        await service.CancelAsync();

        Assert.Equal(HttpMethod.Delete, Assert.Single(handler.Requests).Method);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, """{"code":"CONFIRMATION_INVALID","message":"That confirmation did not match."}""", "CONFIRMATION_INVALID", "That confirmation did not match.")]
    [InlineData(HttpStatusCode.Conflict, """{"code":"LAST_COMPANY_ADMIN","message":"Make someone else a company administrator first."}""", "LAST_COMPANY_ADMIN", "Make someone else a company administrator first.")]
    [InlineData(HttpStatusCode.InternalServerError, "oops", null, "Your account could not be deleted.")]
    public async Task Failures_CarryTheApisCodeAndMessage(HttpStatusCode status, string body, string? code, string message)
    {
        var (service, handler) = Create();
        handler.When("account/deletion", status, body);

        var ex = await Assert.ThrowsAsync<AccountDeletionException>(() => service.RequestDeletionAsync("pw", null));

        Assert.Equal(code, ex.Code);
        Assert.Equal(message, ex.Message);
        Assert.Equal(status, ex.StatusCode);
    }

    [Fact]
    public async Task Export_ReturnsTheBytes()
    {
        var (service, handler) = Create();
        handler.WhenOk("account/export", """{"format":"wildwood-account-export"}""");

        var export = await service.ExportAsync();

        Assert.Equal("""{"format":"wildwood-account-export"}""", System.Text.Encoding.UTF8.GetString(export.Content));
        Assert.EndsWith(".json", export.FileName);
    }
}
