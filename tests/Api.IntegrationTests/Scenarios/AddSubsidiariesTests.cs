using System.Linq.Expressions;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Defra.WasteOrganisations.Api.IntegrationTests.Scenarios;

// The v2 add-subsidiaries against the Compose stack, with organisations this class creates through
// the v2 POST (spec 0010, Tests). Every organisation is new, so no subsidiary has a current link yet.
// A rejected request uses a stored parent and child, so a check that let it through would store a row
public class AddSubsidiariesTests : IntegrationTestBase
{
    private const string MediaType = "application/vnd.defra.waste-organisations+json";

    private static readonly DateOnly FirstJoinerDate = new(2026, 9, 1);
    private static readonly DateOnly SecondJoinerDate = new(2026, 10, 15);

    private sealed record ValidationCase(Func<Guid, Guid, JsonObject> Body, string[] ExpectedKeys);

    // Each body is built from the stored parent and child ids, in that order
    private static readonly Dictionary<string, ValidationCase> s_validationCases = new()
    {
        ["SubsidiariesMissing"] = new((_, _) => new JsonObject(), ["subsidiaries"]),
        ["SubsidiariesEmpty"] = new((_, _) => new JsonObject { ["subsidiaries"] = new JsonArray() }, ["subsidiaries"]),
        ["OrganisationIdMissing"] = new(
            (_, _) => Items(new JsonObject { ["joinerDate"] = "2026-09-01" }),
            ["subsidiaries[0].organisationId"]
        ),
        ["OrganisationIdNotAGuid"] = new((_, _) => Items(Item("not-a-guid")), ["subsidiaries[0].organisationId"]),
        ["OrganisationIdRepeated"] = new(
            (_, childId) => Items(Item(childId.ToString()), Item(childId.ToString())),
            ["subsidiaries[1].organisationId"]
        ),
        ["OrganisationIdOfTheParent"] = new(
            (parentId, childId) => Items(Item(childId.ToString()), Item(parentId.ToString())),
            ["subsidiaries[1].organisationId"]
        ),
        ["JoinerDateMissing"] = new(
            (_, childId) => Items(new JsonObject { ["organisationId"] = childId.ToString() }),
            ["subsidiaries[0].joinerDate"]
        ),
        ["JoinerDateNotADate"] = new(
            (_, childId) => Items(Item(childId.ToString(), "01/09/2026")),
            ["subsidiaries[0].joinerDate"]
        ),
        ["SeveralFailures"] = new(
            (parentId, childId) =>
                Items(Item(childId.ToString(), "2026-13-01"), Item(parentId.ToString()), Item("not-a-guid")),
            ["subsidiaries[0].joinerDate", "subsidiaries[1].organisationId", "subsidiaries[2].organisationId"]
        ),
    };

    public static TheoryData<string> ValidationCases => new(s_validationCases.Keys);

    [Fact]
    public async Task TwoNewSubsidiaries_ShouldBeCreatedAndStored()
    {
        var parentId = await CreateOrganisationAsync();
        var firstId = await CreateOrganisationAsync();
        var secondId = await CreateOrganisationAsync();

        var response = await AddAsync(
            parentId,
            WasteServiceCodes.Rpd,
            Subsidiaries((firstId, "2026-09-01"), (secondId, "2026-10-15"))
        );
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Created, content);
        response.Headers.Location.Should().BeNull();
        var added = await response.Content.ReadFromJsonAsync<AddSubsidiariesResponse>(
            TestContext.Current.CancellationToken
        );
        added!
            .Subsidiaries.Should()
            .Equal(
                new SubsidiaryResponse
                {
                    OrganisationId = firstId,
                    JoinerDate = FirstJoinerDate,
                    Status = "CREATED",
                },
                new SubsidiaryResponse
                {
                    OrganisationId = secondId,
                    JoinerDate = SecondJoinerDate,
                    Status = "CREATED",
                }
            );

        var links = await StoredLinksOfParentAsync(parentId);
        links.Should().HaveCount(2);
        ShouldBeNewLink(links.Single(link => link.ChildOrganisationId == firstId), parentId, FirstJoinerDate);
        ShouldBeNewLink(links.Single(link => link.ChildOrganisationId == secondId), parentId, SecondJoinerDate);
    }

    // The route matches the service without regard to case; the row holds the code itself
    [Fact]
    public async Task ServiceInUpperCase_ShouldBeStoredInLowerCase()
    {
        var parentId = await CreateOrganisationAsync();
        var childId = await CreateOrganisationAsync();

        var response = await AddAsync(parentId, "RPD", Subsidiaries((childId, "2026-09-01")));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Created, content);
        var link = (await StoredLinksOfParentAsync(parentId)).Should().ContainSingle().Subject;
        link.ChildOrganisationId.Should().Be(childId);
        link.Service.Should().Be(WasteServiceCodes.Rpd);
    }

    [Fact]
    public async Task UnknownParent_ShouldBeNotFoundWithEmptyBodyAndStoreNothing()
    {
        var parentId = Guid.NewGuid();
        var childId = await CreateOrganisationAsync();

        var response = await AddAsync(parentId, WasteServiceCodes.Rpd, Subsidiaries((childId, "2026-09-01")));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        content.Should().BeEmpty();
        (await StoredLinksOfParentAsync(parentId)).Should().BeEmpty();
        (await StoredLinksOfChildAsync(childId)).Should().BeEmpty();
    }

    // The valid items are not stored either: nothing is written unless the request gets a 201
    [Fact]
    public async Task OneUnknownSubsidiary_ShouldBeBadRequestUnderItsKeyAndStoreNothing()
    {
        var parentId = await CreateOrganisationAsync();
        var firstId = await CreateOrganisationAsync();
        var thirdId = await CreateOrganisationAsync();

        var response = await AddAsync(
            parentId,
            WasteServiceCodes.Rpd,
            Subsidiaries((firstId, "2026-09-01"), (Guid.NewGuid(), "2026-09-01"), (thirdId, "2026-10-15"))
        );
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, content);
        var errors = JsonNode.Parse(content)!["errors"]!.AsObject();
        errors.Select(error => error.Key).Should().Equal("subsidiaries[1].organisationId");
        errors["subsidiaries[1].organisationId"]!
            .AsArray()
            .Select(message => message!.GetValue<string>())
            .Should()
            .Equal("No organisation has this id.");
        (await StoredLinksOfParentAsync(parentId)).Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(ValidationCases))]
    public async Task InvalidBody_ShouldBeValidationProblemAndStoreNothing(string scenario)
    {
        var validationCase = s_validationCases[scenario];
        var (parentId, childId) = await CreateParentAndChildAsync();

        var response = await AddAsync(parentId, WasteServiceCodes.Rpd, validationCase.Body(parentId, childId));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, content);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        JsonNode.Parse(content)!["errors"]!
            .AsObject()
            .Select(error => error.Key)
            .Should()
            .BeEquivalentTo(validationCase.ExpectedKeys);
        await ShouldStoreNothingAsync(parentId, childId);
    }

    // Empty bodies, as v1 (spec 0001, X-BODY-01)
    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    // See compose.yml: an OAuth client with the read scope only
    [InlineData("ReadOnlyOAuth", HttpStatusCode.Forbidden)]
    public async Task WithoutWriteAccess_ShouldBeRejectedWithEmptyBodyAndStoreNothing(
        string? clientId,
        HttpStatusCode expected
    )
    {
        var (parentId, childId) = await CreateParentAndChildAsync();
        using var client = CreateClient(clientId);

        var response = await AddAsync(
            parentId,
            WasteServiceCodes.Rpd,
            Subsidiaries((childId, "2026-09-01")),
            client: client
        );
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(expected);
        content.Should().BeEmpty();
        await ShouldStoreNothingAsync(parentId, childId);
    }

    // v1 has no endpoint on this path, so routing finds none
    [Theory]
    [InlineData(null)]
    [InlineData($"{MediaType}; version=1")]
    public async Task Version2NotRequested_ShouldBeNotFoundWithEmptyBodyAndStoreNothing(string? accept)
    {
        var (parentId, childId) = await CreateParentAndChildAsync();

        var response = await AddAsync(parentId, WasteServiceCodes.Rpd, Subsidiaries((childId, "2026-09-01")), accept);
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        content.Should().BeEmpty();
        await ShouldStoreNothingAsync(parentId, childId);
    }

    [Fact]
    public async Task Version3Requested_ShouldBeNotAcceptableAndStoreNothing()
    {
        var (parentId, childId) = await CreateParentAndChildAsync();

        var response = await AddAsync(
            parentId,
            WasteServiceCodes.Rpd,
            Subsidiaries((childId, "2026-09-01")),
            $"{MediaType}; version=3"
        );
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotAcceptable, content);
        JsonNode.Parse(content)!["detail"]!.GetValue<string>().Should().Be("Unsupported API version");
        await ShouldStoreNothingAsync(parentId, childId);
    }

    // The wasteService constraint matches no endpoint, so routing answers before authentication
    [Theory]
    [InlineData("IntegrationTest")]
    [InlineData(null)]
    public async Task ServiceNotKnown_ShouldBeNotFoundWithEmptyBodyAndStoreNothing(string? clientId)
    {
        var (parentId, childId) = await CreateParentAndChildAsync();
        using var client = CreateClient(clientId);

        var response = await AddAsync(parentId, "dwt", Subsidiaries((childId, "2026-09-01")), client: client);
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        content.Should().BeEmpty();
        await ShouldStoreNothingAsync(parentId, childId);
    }

    private static object Subsidiaries(params (Guid OrganisationId, string JoinerDate)[] items) =>
        new
        {
            subsidiaries = items
                .Select(item => new { organisationId = item.OrganisationId, joinerDate = item.JoinerDate })
                .ToArray(),
        };

    private static JsonObject Items(params JsonObject[] items) =>
        new() { ["subsidiaries"] = new JsonArray([.. items]) };

    private static JsonObject Item(string organisationId, string joinerDate = "2026-09-01") =>
        new() { ["organisationId"] = organisationId, ["joinerDate"] = joinerDate };

    private static async Task<(Guid ParentId, Guid ChildId)> CreateParentAndChildAsync() =>
        (await CreateOrganisationAsync(), await CreateOrganisationAsync());

    private static async Task<Guid> CreateOrganisationAsync()
    {
        var body = new
        {
            organisation = new
            {
                name = "Acme Waste Ltd",
                companiesHouseNumber = CompaniesHouseNumbers.Generate(),
                regulatorNation = "GB-ENG",
                organisationType = "LTD",
                addresses = new[] { Address(NewSuffix(), "REGISTERED") },
            },
        };
        var response = await PostAsync(body);
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Created, content);

        var created = await response.Content.ReadFromJsonAsync<CreateOrganisationResponse>(
            TestContext.Current.CancellationToken
        );

        return created!.Organisation.Id;
    }

    private static async Task<HttpResponseMessage> AddAsync(
        Guid parentId,
        string service,
        object body,
        string? accept = AcceptV2,
        HttpClient? client = null
    )
    {
        using var defaultClient = CreateClient();
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            Testing.Endpoints.Organisations.SubsidiariesPost(parentId.ToString(), service)
        )
        {
            Content = JsonContent.Create(body),
        };
        if (accept is not null)
            request.Headers.TryAddWithoutValidation("Accept", accept);

        return await (client ?? defaultClient).SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task ShouldStoreNothingAsync(Guid parentId, Guid childId)
    {
        (await StoredLinksOfParentAsync(parentId)).Should().BeEmpty();
        (await StoredLinksOfChildAsync(childId)).Should().BeEmpty();
    }

    private static Task<List<Subsidiary>> StoredLinksOfParentAsync(Guid parentId) =>
        StoredLinksAsync(link => link.ParentOrganisationId == parentId);

    private static Task<List<Subsidiary>> StoredLinksOfChildAsync(Guid childId) =>
        StoredLinksAsync(link => link.ChildOrganisationId == childId);

    private static async Task<List<Subsidiary>> StoredLinksAsync(Expression<Func<Subsidiary, bool>> predicate)
    {
        await using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();

        return await context
            .Subsidiaries.AsNoTracking()
            .Where(predicate)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    private static void ShouldBeNewLink(Subsidiary link, Guid parentId, DateOnly joinerDate)
    {
        link.ParentOrganisationId.Should().Be(parentId);
        link.Service.Should().Be(WasteServiceCodes.Rpd);
        link.ValidFrom.Should().Be(joinerDate);
        link.ValidTo.Should().BeNull();
        link.ExternalSubsidiaryId.Should().BeNull();
    }
}
