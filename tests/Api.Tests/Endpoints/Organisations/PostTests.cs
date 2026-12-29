using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Extensions;
using Defra.WasteOrganisations.Api.Services;
using Defra.WasteOrganisations.Api.Utils;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Organisation = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Organisation;

namespace Defra.WasteOrganisations.Api.Tests.Endpoints.Organisations;

// Validation, authentication and versioning all run before the handler, so these tests need no
// Postgres; the service is a substitute, which also proves a rejected request never reaches it.
// The stored rows are covered by Api.IntegrationTests
public class PostTests(ApiWebApplicationFactory factory, ITestOutputHelper outputHelper)
    : EndpointTestBase(factory, outputHelper)
{
    private const string MediaType = "application/vnd.defra.waste-organisations+json";
    private static readonly DateTime s_now = new(2026, 11, 4, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly s_today = new(2026, 7, 1);

    // Shared rather than inline, since a constant array argument is allocated on every call (CA1861)
    private static readonly string[] s_correspondence = ["CORRESPONDENCE"];
    private static readonly string[] s_principal = ["PRINCIPAL"];

    private IPostgresOrganisationService MockOrganisationService { get; } =
        Substitute.For<IPostgresOrganisationService>();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);

        services.AddTransient<IPostgresOrganisationService>(_ => MockOrganisationService);

        var londonClock = Substitute.For<ILondonClock>();
        londonClock.Today.Returns(s_today);
        services.AddSingleton(londonClock);
    }

    // object[] so that a test can send what is not a wire name, such as 999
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
    public async Task WhenValidRequest_ShouldCreate()
    {
        GivenTheServiceStoresTheOrganisation();

        var response = await SendPost(
            Ltd(
                Address("REGISTERED", "PRINCIPAL"),
                new
                {
                    addressTypes = s_correspondence,
                    addressLine1 = "Tower, Main Road",
                    townOrCity = "Dublin",
                    countryIso = "ie",
                }
            )
        );
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (
            await response.Content.ReadFromJsonAsync<CreateOrganisationResponse>(TestContext.Current.CancellationToken)
        )!
            .Organisation
            .Id;
        response.Headers.Location.Should().Be($"/organisations/{id}");
        await MockOrganisationService.Received(1).OrganisationTypeIdAsync("LTD", Arg.Any<CancellationToken>());
        await VerifyJson(content);
    }

    [Fact]
    public async Task WhenValidRequest_ShouldGiveTheLondonDateToTheServiceAndTheResponse()
    {
        GivenTheServiceStoresTheOrganisation();

        var response = await SendPost(Ltd(Address("REGISTERED", "PRINCIPAL")));
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (Organisation)
            MockOrganisationService
                .ReceivedCalls()
                .Single(call => call.GetMethodInfo().Name == nameof(IPostgresOrganisationService.CreateAsync))
                .GetArguments()[0]!;
        created.ValidFrom.Should().Be(s_today);
        created.Addresses.Should().HaveCount(2).And.OnlyContain(link => link.ValidFrom == s_today);
        body["organisation"]!["validFrom"]!.GetValue<string>().Should().Be("2026-07-01");
    }

    [Fact]
    public async Task WhenRegulatorNationInLowerCase_ShouldCreate()
    {
        GivenTheServiceStoresTheOrganisation();

        var response = await SendPost(
            new
            {
                organisation = new
                {
                    name = "Acme Waste Ltd",
                    companiesHouseNumber = "12345678",
                    regulatorNation = "gb-eng",
                    organisationType = "LTD",
                    addresses = new[] { Address("REGISTERED") },
                },
            }
        );

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (Organisation)
            MockOrganisationService
                .ReceivedCalls()
                .Single(call => call.GetMethodInfo().Name == nameof(IPostgresOrganisationService.CreateAsync))
                .GetArguments()[0]!;
        created.RegulatorNation.Should().Be("GB-ENG");
    }

    [Fact]
    public async Task WhenSoleTraderWithoutTradingName_ShouldBeValidationProblem()
    {
        var response = await SendPost(
            new
            {
                organisation = new
                {
                    name = "Acme",
                    regulatorNation = "GB-WLS",
                    organisationType = "SOLE_TRADER",
                    addresses = new[] { Address("PRINCIPAL") },
                },
            }
        );

        await ShouldBeValidationProblem(response, "organisation.tradingName");
    }

    [Fact]
    public async Task WhenSecondAddressIsUkWithoutPostcode_ShouldBeValidationProblem()
    {
        var response = await SendPost(
            Ltd(
                Address("REGISTERED"),
                new
                {
                    addressTypes = s_correspondence,
                    addressLine1 = "1 Mill Lane",
                    townOrCity = "Testville",
                    countryIso = "GB",
                }
            )
        );

        await ShouldBeValidationProblem(response, "organisation.addresses[1].postcode");
    }

    // The framework's validation would skip the organisation's rules once the address has an
    // attribute error, hiding the missing tradingName (spec 0005, Decisions)
    [Fact]
    public async Task WhenAddressLine1AndTradingNameMissing_ShouldReportBoth()
    {
        var response = await SendPost(
            new
            {
                organisation = new
                {
                    regulatorNation = "GB-SCT",
                    organisationType = "SOLE_TRADER",
                    addresses = new[]
                    {
                        new
                        {
                            addressTypes = s_principal,
                            townOrCity = "Testville",
                            postcode = "AB1 2CD",
                            countryIso = "GB",
                        },
                    },
                },
            }
        );

        await ShouldBeValidationProblem(response, "organisation.addresses[0].addressLine1", "organisation.tradingName");
    }

    [Fact]
    public async Task WhenOrganisationTypeUnknown_ShouldReportItAlone()
    {
        var response = await SendPost(
            new
            {
                organisation = new
                {
                    regulatorNation = "GB-NIR",
                    organisationType = "NOT_A_TYPE",
                    addresses = new[] { Address("CORRESPONDENCE") },
                },
            }
        );

        await ShouldBeValidationProblem(response, "organisation.organisationType");
    }

    [Fact]
    public async Task WhenAddressTypesHoldAWireName_ShouldCreate()
    {
        GivenTheServiceStoresTheOrganisation();

        var response = await SendPost(Ltd(Address("REGISTERED")));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        await MockOrganisationService.Received(1).CreateAsync(Arg.Any<Organisation>(), Arg.Any<CancellationToken>());
    }

    // The plain JsonStringEnumConverter reads integers and numeric strings too, which bound a kind
    // no usage type has: it passed validation and failed in the mapping with a 500
    [Fact]
    public async Task WhenAddressTypesHoldAnInteger_ShouldBeBadRequestWithDetail() => await ShouldRejectAddressTypes(0);

    [Fact]
    public async Task WhenAddressTypesHoldAWireNameAndAnInteger_ShouldBeBadRequestWithDetail() =>
        await ShouldRejectAddressTypes("REGISTERED", 999);

    [Fact]
    public async Task WhenAddressTypesHoldAWireNameAndANumericString_ShouldBeBadRequestWithDetail() =>
        await ShouldRejectAddressTypes("REGISTERED", "999");

    [Theory]
    [InlineData("MalformedJson", "{\"organisation\": ")]
    [InlineData(
        "AddressTypesIsString",
        """{"organisation":{"name":"Acme Waste Ltd","companiesHouseNumber":"12345678","regulatorNation":"GB-ENG","organisationType":"LTD","addresses":[{"addressTypes":"REGISTERED","addressLine1":"12 High Street","townOrCity":"Testville","postcode":"AB1 2CD","countryIso":"GB"}]}}"""
    )]
    public async Task WhenBodyUnreadable_ShouldBeBadRequestWithDetail(string scenario, string body)
    {
        var response = await SendPost(new StringContent(body, Encoding.UTF8, "application/json"));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await ShouldNotHaveCalledTheService();
        await VerifyJson(content).UseParameters(scenario);
    }

    // v1 has no POST /organisations, so a request that does not ask for v2 keeps v1's 405
    // (spec 0004, X-ROUTE-01)
    [Theory]
    [InlineData(null)]
    [InlineData($"{MediaType}; version=1")]
    public async Task WhenVersion2NotRequested_ShouldBeMethodNotAllowed(string? acceptHeaderValue)
    {
        var response = await SendPost(Ltd(), acceptHeaderValue: acceptHeaderValue);

        response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        response.Content.Headers.Allow.Should().Equal("GET");
        await ShouldNotHaveCalledTheService();
    }

    [Fact]
    public async Task WhenVersion3Requested_ShouldBeNotAcceptable()
    {
        var response = await SendPost(Ltd(), acceptHeaderValue: $"{MediaType}; version=3");
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotAcceptable);
        await ShouldNotHaveCalledTheService();
        await VerifyJson(content);
    }

    [Fact]
    public async Task WhenNoCredentials_ShouldBeUnauthorizedWithEmptyBody()
    {
        var response = await SendPost(Ltd(), CreateClient(addAuthorizationHeader: false));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        content.Should().BeEmpty();
        await ShouldNotHaveCalledTheService();
    }

    [Fact]
    public async Task WhenReadOnlyCredentials_ShouldBeForbiddenWithEmptyBody()
    {
        var response = await SendPost(Ltd(), CreateClient(testUser: TestUser.ReadOnly));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        content.Should().BeEmpty();
        await ShouldNotHaveCalledTheService();
    }

    [Fact]
    public async Task WhenOrganisationAlreadyExists_ShouldBeConflictWithTheExistingId()
    {
        GivenTheServiceStoresTheOrganisation();
        var existingId = GivenTheNumberIsStored();

        var response = await SendPost(Ltd());
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        response.Headers.Location.Should().Be($"/organisations/{existingId}");
        problem["type"]!.GetValue<string>().Should().Be("https://tools.ietf.org/html/rfc9110#section-15.5.10");
        problem["title"]!.GetValue<string>().Should().Be("Organisation already exists");
        problem["status"]!.GetValue<int>().Should().Be(409);
        problem["detail"]!
            .GetValue<string>()
            .Should()
            .Be("An organisation with this companiesHouseNumber already exists.");
        problem["organisationId"]!.GetValue<Guid>().Should().Be(existingId);
    }

    private async Task ShouldBeValidationProblem(HttpResponseMessage response, params string[] keys)
    {
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(
            TestContext.Current.CancellationToken
        );
        problem!.Errors.Keys.Should().BeEquivalentTo(keys);
        await ShouldNotHaveCalledTheService();
        await VerifyJson(content);
    }

    private async Task ShouldRejectAddressTypes(params object[] addressTypes)
    {
        var response = await SendPost(Ltd(Address(addressTypes)));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken);
        problem!.Detail.Should().Contain("addressTypes");
        await ShouldNotHaveCalledTheService();
    }

    private async Task ShouldNotHaveCalledTheService() =>
        await MockOrganisationService
            .DidNotReceive()
            .CreateAsync(Arg.Any<Organisation>(), Arg.Any<CancellationToken>());

    // Stands in for PostgresOrganisationService: sets the navigations and timestamps the stored
    // organisation has, as the response mapping needs them
    private void GivenTheServiceStoresTheOrganisation()
    {
        var organisationType = new OrganisationType { Id = Guid.NewGuid(), Code = "LTD" };
        var usageTypes = Enum.GetValues<AddressType>()
            .Select(kind => new AddressUsageType { Id = Guid.NewGuid(), Name = kind.ToJsonValue() })
            .ToList();

        MockOrganisationService
            .OrganisationTypeIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(organisationType.Id);
        MockOrganisationService
            .UsageTypeIdsAsync(Arg.Any<CancellationToken>())
            .Returns(usageTypes.ToDictionary(u => u.Name.FromJsonValue<AddressType>(), u => u.Id));
        MockOrganisationService
            .CreateAsync(Arg.Any<Organisation>(), Arg.Any<CancellationToken>())
            .Returns(args =>
            {
                var organisation = (Organisation)args[0];
                organisation.OrganisationType = organisationType;
                organisation.CreatedAt = organisation.UpdatedAt = s_now;

                foreach (var link in organisation.Addresses)
                    link.UsageType = usageTypes.Single(u => u.Id == link.UsageTypeId);

                return new OrganisationCreated(organisation);
            });
    }

    private Guid GivenTheNumberIsStored()
    {
        var existingId = Guid.NewGuid();

        MockOrganisationService
            .CreateAsync(Arg.Any<Organisation>(), Arg.Any<CancellationToken>())
            .Returns(new OrganisationAlreadyExists(existingId));

        return existingId;
    }

    private Task<HttpResponseMessage> SendPost(
        object body,
        HttpClient? client = null,
        string? acceptHeaderValue = $"{MediaType}; version=2"
    ) => SendPost(JsonContent.Create(body), client, acceptHeaderValue);

    private Task<HttpResponseMessage> SendPost(
        HttpContent content,
        HttpClient? client = null,
        string? acceptHeaderValue = $"{MediaType}; version=2"
    ) => SendAsync(HttpMethod.Post, Testing.Endpoints.Organisations.Post(), content, client, acceptHeaderValue);
}
