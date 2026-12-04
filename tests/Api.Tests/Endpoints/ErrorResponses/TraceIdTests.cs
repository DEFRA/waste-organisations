using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Extensions;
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
    private static readonly DateTime s_now = new(2026, 11, 4, 12, 0, 0, DateTimeKind.Utc);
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

    private static object Address(params object[] addressTypes) =>
        new
        {
            addressTypes,
            addressLine1 = "12 High Street",
            townOrCity = "Testville",
            postcode = "AB1 2CD",
            countryIso = "GB",
        };

    private static object Ltd(params object[] addresses) =>
        new
        {
            organisation = new
            {
                name = "Acme Waste Ltd",
                companiesHouseNumber = "12345678",
                regulatorNation = "GB-ENG",
                organisationType = "LTD",
                addresses = addresses.Length > 0 ? addresses : new[] { Address("REGISTERED") },
            },
        };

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
        GivenTheServiceStoresTheOrganisation();
        GivenTheNumberIsStored();

        var response = await SendWithRequestId(
            HttpMethod.Post,
            Testing.Endpoints.Organisations.Post(),
            JsonContent.Create(Ltd())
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

    // Stands in for PostgresOrganisationService: sets the navigations and timestamps the stored
    // organisation has, as the response mapping needs them
    private void GivenTheServiceStoresTheOrganisation()
    {
        var organisationType = new OrganisationType { Id = Guid.NewGuid(), Code = "LTD" };
        var usageTypes = Enum.GetValues<AddressType>()
            .Select(kind => new AddressUsageType { Id = Guid.NewGuid(), Name = kind.ToJsonValue() })
            .ToList();

        MockPostgresOrganisationService
            .OrganisationTypeIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(organisationType.Id);
        MockPostgresOrganisationService
            .UsageTypeIdsAsync(Arg.Any<CancellationToken>())
            .Returns(usageTypes.ToDictionary(u => u.Name.FromJsonValue<AddressType>(), u => u.Id));
        MockPostgresOrganisationService
            .CreateAsync(Arg.Any<Organisation>(), Arg.Any<CancellationToken>())
            .Returns(args =>
            {
                var organisation = (Organisation)args[0];
                organisation.OrganisationType = organisationType;
                organisation.ValidFrom = organisation.CreatedAt = organisation.UpdatedAt = s_now;

                foreach (var link in organisation.Addresses)
                    link.UsageType = usageTypes.Single(u => u.Id == link.UsageTypeId);

                return new OrganisationCreated(organisation);
            });
    }

    private void GivenTheNumberIsStored() =>
        MockPostgresOrganisationService
            .CreateAsync(Arg.Any<Organisation>(), Arg.Any<CancellationToken>())
            .Returns(new OrganisationAlreadyExists(Guid.NewGuid()));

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
