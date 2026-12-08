using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Address = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Address;
using Organisation = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Organisation;

namespace Defra.WasteOrganisations.Api.Tests.Endpoints.Organisations.Subsidiaries;

// The service is a substitute, so these tests need no Postgres; the stored links and their
// selection are covered by Api.IntegrationTests
public class GetTests(ApiWebApplicationFactory factory, ITestOutputHelper outputHelper)
    : EndpointTestBase(factory, outputHelper)
{
    private const string MediaType = "application/vnd.defra.waste-organisations+json";
    private static readonly Guid s_parentId = new("0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d");
    private static readonly Guid s_firstId = new("0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10");
    private static readonly Guid s_secondId = new("0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b");
    private static readonly DateTime s_created = new(2026, 11, 4, 12, 0, 0, DateTimeKind.Utc);

    private ISubsidiaryService MockSubsidiaryService { get; } = Substitute.For<ISubsidiaryService>();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);

        services.AddTransient<ISubsidiaryService>(_ => MockSubsidiaryService);
    }

    [Fact]
    public async Task WhenSubsidiariesFound_ShouldBeOk()
    {
        GivenTheServiceReturns([
            StoredOrganisation(s_firstId, "Acme Waste Ltd"),
            StoredOrganisation(s_secondId, "Beta Recycling Ltd"),
        ]);

        var response = await SendGet(s_parentId.ToString(), "rpd");
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        content.Should().NotContainAny("externalOrganisationId", "externalSubsidiaryId", "joinerDate");
        await MockSubsidiaryService.Received(1).GetAsync(s_parentId, "rpd", Arg.Any<CancellationToken>());
        await VerifyJson(content).DontScrubGuids().DontScrubDateTimes();
    }

    [Fact]
    public async Task WhenNoSubsidiaries_ShouldBeOkWithAnEmptyList()
    {
        GivenTheServiceReturns([]);

        var response = await SendGet(s_parentId.ToString(), "rpd");
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        content.Should().Be("""{"subsidiaries":[]}""");
    }

    [Fact]
    public async Task WhenOrganisationNotFound_ShouldBeNotFoundWithEmptyBody()
    {
        GivenTheServiceReturns(null);

        var response = await SendGet(s_parentId.ToString(), "rpd");
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        content.Should().BeEmpty();
        await MockSubsidiaryService.Received(1).GetAsync(s_parentId, "rpd", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WhenServiceInUpperCase_ShouldReadInTheServiceCode()
    {
        GivenTheServiceReturns([]);

        var response = await SendGet(s_parentId.ToString(), "RPD");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await MockSubsidiaryService.Received(1).GetAsync(s_parentId, "rpd", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WhenNoCredentials_ShouldBeUnauthorizedWithEmptyBody()
    {
        var response = await SendGet(s_parentId.ToString(), "rpd", CreateClient(addAuthorizationHeader: false));

        await ShouldBeEmpty(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WhenWriteOnlyCredentials_ShouldBeForbiddenWithEmptyBody()
    {
        var response = await SendGet(s_parentId.ToString(), "rpd", CreateClient(testUser: TestUser.WriteOnly));

        await ShouldBeEmpty(response, HttpStatusCode.Forbidden);
    }

    // v1 has no endpoint on this path, so routing matches nothing
    [Theory]
    [InlineData(null)]
    [InlineData($"{MediaType}; version=1")]
    public async Task WhenVersion2NotRequested_ShouldBeNotFoundWithEmptyBody(string? acceptHeaderValue)
    {
        var response = await SendGet(s_parentId.ToString(), "rpd", acceptHeaderValue: acceptHeaderValue);

        await ShouldBeEmpty(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WhenVersion3Requested_ShouldBeNotAcceptable()
    {
        var response = await SendGet(s_parentId.ToString(), "rpd", acceptHeaderValue: $"{MediaType}; version=3");

        response.StatusCode.Should().Be(HttpStatusCode.NotAcceptable);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken);
        problem!.Detail.Should().Be("Unsupported API version");
        await ShouldNotHaveCalledTheService();
    }

    [Theory]
    [InlineData("0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d", "dwt", true)]
    [InlineData("0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d", "dwt", false)]
    [InlineData("not-a-guid", "rpd", true)]
    [InlineData("not-a-guid", "rpd", false)]
    public async Task WhenRouteDoesNotMatch_ShouldBeNotFoundWithEmptyBody(string id, string service, bool authenticated)
    {
        var response = await SendGet(id, service, CreateClient(addAuthorizationHeader: authenticated));

        await ShouldBeEmpty(response, HttpStatusCode.NotFound);
    }

    private async Task ShouldBeEmpty(HttpResponseMessage response, HttpStatusCode statusCode)
    {
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(statusCode);
        content.Should().BeEmpty();
        await ShouldNotHaveCalledTheService();
    }

    private async Task ShouldNotHaveCalledTheService() =>
        await MockSubsidiaryService
            .DidNotReceive()
            .GetAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

    private void GivenTheServiceReturns(IReadOnlyList<Organisation>? subsidiaries) =>
        MockSubsidiaryService
            .GetAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(subsidiaries);

    private static Organisation StoredOrganisation(Guid id, string name)
    {
        var organisationType = new OrganisationType { Id = Guid.NewGuid(), Code = "LTD" };
        var organisation = new Organisation
        {
            Id = id,
            Name = name,
            TradingName = "Acme",
            CompaniesHouseNumber = "12345678",
            RegulatorNation = "GB-ENG",
            OrganisationTypeId = organisationType.Id,
            OrganisationType = organisationType,
            ValidFrom = s_created,
            CreatedAt = s_created,
            UpdatedAt = s_created,
        };
        var millHouse = new Address
        {
            Id = Guid.NewGuid(),
            AddressLine1 = "Unit 4, Mill House",
            AddressLine2 = "12A High Street",
            TownOrCity = "Testville",
            County = "Testshire",
            Postcode = "AB1 2CD",
            CountryIso = "GB",
            CreatedAt = s_created,
            UpdatedAt = s_created,
        };
        var harbourRoad = new Address
        {
            Id = Guid.NewGuid(),
            AddressLine1 = "12 Harbour Road",
            TownOrCity = "Hong Kong",
            CountryIso = "HK",
            CreatedAt = s_created,
            UpdatedAt = s_created,
        };

        organisation.Addresses.Add(Link(organisation, millHouse, "REGISTERED"));
        organisation.Addresses.Add(Link(organisation, millHouse, "PRINCIPAL"));
        organisation.Addresses.Add(Link(organisation, harbourRoad, "CORRESPONDENCE"));

        return organisation;
    }

    private static OrganisationAddress Link(Organisation organisation, Address address, string usageType)
    {
        var addressUsageType = new AddressUsageType { Id = Guid.NewGuid(), Name = usageType };

        return new OrganisationAddress
        {
            Id = Guid.NewGuid(),
            OrganisationId = organisation.Id,
            Organisation = organisation,
            AddressId = address.Id,
            Address = address,
            UsageTypeId = addressUsageType.Id,
            UsageType = addressUsageType,
            ValidFrom = s_created,
            CreatedAt = s_created,
            UpdatedAt = s_created,
        };
    }

    private Task<HttpResponseMessage> SendGet(
        string id,
        string service,
        HttpClient? client = null,
        string? acceptHeaderValue = $"{MediaType}; version=2"
    ) =>
        SendAsync(
            HttpMethod.Get,
            Testing.Endpoints.Organisations.SubsidiariesGet(id, service),
            client: client,
            acceptHeaderValue: acceptHeaderValue
        );
}
