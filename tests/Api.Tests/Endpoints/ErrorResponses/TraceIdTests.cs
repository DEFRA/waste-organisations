using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Services;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Organisation = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Organisation;

namespace Defra.WasteOrganisations.Api.Tests.Endpoints.ErrorResponses;

public class TraceIdTests(ApiWebApplicationFactory factory, ITestOutputHelper outputHelper)
    : EndpointTestBase(factory, outputHelper)
{
    private const string MediaType = "application/vnd.defra.waste-organisations+json";
    private const string RequestId = "test-request-id";

    private const string ValidBody = """
        {"organisation":{"name":"Acme Waste Ltd","companiesHouseNumber":"12345678","regulatorNation":"GB-ENG","organisationType":"LTD","addresses":[{"addressTypes":["REGISTERED"],"addressLine1":"12 High Street","townOrCity":"Testville","postcode":"AB1 2CD","countryIso":"GB"}]}}
        """;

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

    [Fact]
    public async Task WhenV2OrganisationExists_ShouldReturnRequestIdAsTraceId()
    {
        GivenAnOrganisationWithTheCompaniesHouseNumberIsStored();

        var response = await SendWithRequestId(
            HttpMethod.Post,
            Testing.Endpoints.Organisations.Post(),
            new StringContent(ValidBody, Encoding.UTF8, "application/json")
        );

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await TraceIdOf(response)).Should().Be(RequestId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task WhenV2RequestIdIsMissingOrBlank_ShouldKeepFrameworkTraceId(string? requestId)
    {
        var response = await SendWithRequestId(
            HttpMethod.Post,
            Testing.Endpoints.Organisations.Post(),
            new StringContent("{}", Encoding.UTF8, "application/json"),
            requestId
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await TraceIdOf(response)).Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task WhenV1RequestIsInvalid_ShouldKeepFrameworkTraceId()
    {
        var response = await SendWithRequestId(
            HttpMethod.Put,
            Testing.Endpoints.Organisations.Put(s_id),
            JsonContent.Create(new { BusinessCountry = "Invalid" }),
            acceptHeaderValue: null
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await TraceIdOf(response)).Should().NotBeNullOrWhiteSpace().And.NotBe(RequestId);
    }

    [Fact]
    public async Task WhenV1ServiceThrows_ShouldKeepFrameworkTraceId()
    {
        MockOrganisationService
            .Get(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Throws(new InvalidOperationException("Test failure"));

        var response = await SendWithRequestId(
            HttpMethod.Get,
            Testing.Endpoints.Organisations.Get(s_id),
            acceptHeaderValue: null
        );

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await TraceIdOf(response)).Should().NotBeNullOrWhiteSpace().And.NotBe(RequestId);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("3")]
    public async Task WhenVersionIsNotSupported_ShouldKeepFrameworkTraceId(string version)
    {
        var response = await SendWithRequestId(
            HttpMethod.Get,
            Testing.Endpoints.Organisations.Get(s_id),
            acceptHeaderValue: $"{MediaType}; version={version}"
        );

        response.StatusCode.Should().Be(HttpStatusCode.NotAcceptable);
        (await TraceIdOf(response)).Should().NotBeNullOrWhiteSpace().And.NotBe(RequestId);
    }

    private void GivenAnOrganisationWithTheCompaniesHouseNumberIsStored()
    {
        MockPostgresOrganisationService
            .OrganisationTypeIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Guid.NewGuid());
        MockPostgresOrganisationService
            .UsageTypeIdsAsync(Arg.Any<CancellationToken>())
            .Returns(Enum.GetValues<AddressType>().ToDictionary(type => type, _ => Guid.NewGuid()));
        MockPostgresOrganisationService
            .CreateAsync(Arg.Any<Organisation>(), Arg.Any<CancellationToken>())
            .Returns(new OrganisationAlreadyExists(Guid.NewGuid()));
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

        if (requestId is not null)
            client.DefaultRequestHeaders.TryAddWithoutValidation("x-cdp-request-id", requestId);

        return await SendAsync(method, path, content, client, acceptHeaderValue);
    }

    private static async Task<string?> TraceIdOf(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        return JsonNode.Parse(content)?["traceId"]?.GetValue<string>();
    }
}
