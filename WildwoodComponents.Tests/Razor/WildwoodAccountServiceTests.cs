using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using WildwoodComponents.Razor.Services;
using WildwoodComponents.Tests.TestHelpers;

namespace WildwoodComponents.Tests.Razor;

/// <summary>
/// The server-side half of the AccountDeletion ViewComponent: it forwards only the account paths,
/// puts the session token on each request (never on the shared client), and relays the API's answer.
/// </summary>
public class WildwoodAccountServiceTests
{
    private static (WildwoodAccountService Service, FakeHttpMessageHandler Handler, HttpClient Client) Create()
    {
        var handler = new FakeHttpMessageHandler();
        var client = handler.CreateClient("https://api.test/api/");
        var service = new WildwoodAccountService(client, new FakeSessionManager("session-jwt"), NullLogger<WildwoodAccountService>.Instance);
        return (service, handler, client);
    }

    [Fact]
    public async Task Forward_PutsTheSessionTokenOnTheRequest_NotOnTheSharedClient()
    {
        var (service, handler, client) = Create();
        handler.WhenOk("account/deletion", """{"enabled":true}""");

        var response = await service.ForwardAsync(HttpMethod.Get, "account/deletion");

        Assert.Equal(200, response.StatusCode);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://api.test/api/account/deletion", request.Url);
        Assert.Equal("Bearer session-jwt", request.Authorization);
        Assert.Null(client.DefaultRequestHeaders.Authorization);
    }

    [Fact]
    public async Task Forward_RelaysTheApisRefusalUnchanged()
    {
        var (service, handler, _) = Create();
        handler.When("account/deletion", HttpStatusCode.Conflict, """{"code":"ALREADY_SCHEDULED","message":"This account is already scheduled for deletion."}""");

        var response = await service.ForwardAsync(HttpMethod.Post, "account/deletion", new { password = "pw" });

        Assert.Equal(409, response.StatusCode);
        Assert.Contains("ALREADY_SCHEDULED", System.Text.Encoding.UTF8.GetString(response.Content));
        Assert.Contains("\"password\":\"pw\"", handler.Requests[0].Body);
    }

    [Theory]
    [InlineData("users/someone-else")]
    [InlineData("account/deletion/../../users")]
    [InlineData("account-deletion/erasures")]
    public async Task Forward_RefusesAnyOtherPath(string path)
    {
        var (service, handler, _) = Create();

        await Assert.ThrowsAsync<ArgumentException>(() => service.ForwardAsync(HttpMethod.Get, path));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Status_IsNull_WhenTheApiSaysNo()
    {
        var (service, handler, _) = Create();
        handler.When("account/deletion", HttpStatusCode.Unauthorized, "");

        Assert.Null(await service.GetDeletionStatusAsync());
    }
}
