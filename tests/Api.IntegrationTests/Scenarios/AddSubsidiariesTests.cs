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
// the v2 POST (spec 0010, Tests). Every organisation is new, so no subsidiary has a current link yet
public class AddSubsidiariesTests : IntegrationTestBase
{
    private static readonly DateOnly FirstJoinerDate = new(2026, 9, 1);
    private static readonly DateOnly SecondJoinerDate = new(2026, 10, 15);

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

    private static object Subsidiaries(params (Guid OrganisationId, string JoinerDate)[] items) =>
        new
        {
            subsidiaries = items
                .Select(item => new { organisationId = item.OrganisationId, joinerDate = item.JoinerDate })
                .ToArray(),
        };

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

    private static async Task<HttpResponseMessage> AddAsync(Guid parentId, string service, object body)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            Testing.Endpoints.Organisations.SubsidiariesPost(parentId.ToString(), service)
        )
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.TryAddWithoutValidation("Accept", AcceptV2);

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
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
