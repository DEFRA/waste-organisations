using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Services;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Defra.WasteOrganisations.Api.Tests.Endpoints.ErrorResponses;

public class TraceIdTests(ApiWebApplicationFactory factory, ITestOutputHelper outputHelper)
    : EndpointTestBase(factory, outputHelper)
{
    private const string MediaType = "application/vnd.defra.waste-organisations+json";
    private const string RequestId = "test-request-id";
    private static readonly Guid s_id = new("0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10");

    private IPostgresOrganisationService MockPostgresOrganisationService { get; } =
        Substitute.For<IPostgresOrganisationService>();

    private IOrganisationService MockOrganisationService { get; } = Substitute.For<IOrganisationService>();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);

        services.AddTransient<IPostgresOrganisationService>(_ => MockPostgresOrganisationService);
        services.AddTransient<IOrganisationService>(_ => MockOrganisationService);
    }

    [Fact]
    public async Task WhenV2ServiceThrows_ShouldReturnRequestIdAsTraceId()
    {
        MockPostgresOrganisationService
            .GetAsync(s_id, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Test failure"));

        var response = await SendWithRequestId(HttpMethod.Get, Testing.Endpoints.Organisations.Get(s_id));

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await TraceIdOf(response)).Should().Be(RequestId);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"organisation\": ")]
    public async Task WhenV2BodyIsRejected_ShouldReturnRequestIdAsTraceId(string body)
    {
        var response = await SendWithRequestId(
            HttpMethod.Post,
            Testing.Endpoints.Organisations.Post(),
            new StringContent(body, Encoding.UTF8, "application/json")
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await TraceIdOf(response)).Should().Be(RequestId);
    }

    [Fact]
    public async Task WhenV2RequestsV1OnlyEndpoint_ShouldReturnRequestIdAsTraceId()
    {
        var response = await SendWithRequestId(HttpMethod.Put, Testing.Endpoints.Organisations.Put(s_id));

        response.StatusCode.Should().Be(HttpStatusCode.NotAcceptable);
        (await TraceIdOf(response)).Should().Be(RequestId);
    }

    private async Task<HttpResponseMessage> SendWithRequestId(
        HttpMethod method,
        string path,
        HttpContent? content = null,
        string? requestId = RequestId,
        string? acceptHeaderValue = $"{MediaType}; version=2"
    )
    {
        var client = CreateClient();
        var request = new HttpRequestMessage(method, path) { Content = content };

        if (requestId is not null)
            request.Headers.TryAddWithoutValidation("x-cdp-request-id", requestId);

        if (acceptHeaderValue is not null)
            request.Headers.TryAddWithoutValidation("Accept", acceptHeaderValue);

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<string?> TraceIdOf(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        return JsonNode.Parse(content)!["traceId"]?.GetValue<string>();
    }
}
