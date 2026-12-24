using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Microsoft.Extensions.DependencyInjection;

namespace Defra.WasteOrganisations.Api.IntegrationTests.Scenarios;

// The v2 subsidiaries read against the Compose stack (spec 0012, Tests). Every date is ten days or more
// from today, so the day's difference between UTC and London cannot change a result
public class GetSubsidiariesTests : AddSubsidiariesTestBase
{
    private const string FirstJoinerDate = "2026-09-01";
    private const string LaterJoinerDate = "2026-10-15";
    private const string AcceptV3 = "application/vnd.defra.waste-organisations+json; version=3";

    [Fact]
    public async Task ParentWithTwoSubsidiaries_ShouldListBothInIdOrder()
    {
        var parentId = await CreateOrganisationAsync();
        var inIdOrder = InPostgresUuidOrder(await CreateOrganisationAsync(), await CreateOrganisationAsync());
        await ShouldAddAsync(parentId, (inIdOrder[1], FirstJoinerDate), (inIdOrder[0], LaterJoinerDate));

        var subsidiaries = await ShouldGetSubsidiariesAsync(parentId);

        subsidiaries.Select(subsidiary => subsidiary.Id).Should().Equal(inIdOrder);
        subsidiaries
            .Should()
            .BeEquivalentTo(
                [await GetOrganisationAsync(inIdOrder[0]), await GetOrganisationAsync(inIdOrder[1])],
                options => options.WithStrictOrdering()
            );
    }

    // The add ends the first link on the later date and stores a second one, so two links name the child
    [Fact]
    public async Task JoinerDateMovedLater_ShouldListTheSubsidiaryOnce()
    {
        var parentId = await CreateOrganisationAsync();
        var childId = await CreateOrganisationAsync();
        await ShouldAddAsync(parentId, (childId, FirstJoinerDate));
        await ShouldAddAsync(parentId, (childId, LaterJoinerDate));

        var subsidiaries = await ShouldGetSubsidiariesAsync(parentId);

        subsidiaries.Select(subsidiary => subsidiary.Id).Should().Equal(childId);
    }

    [Fact]
    public async Task SubsidiaryOfASubsidiary_ShouldBeListedUnderItsOwnParentOnly()
    {
        var topId = await CreateOrganisationAsync();
        var middleId = await CreateOrganisationAsync();
        var bottomId = await CreateOrganisationAsync();
        await ShouldAddAsync(topId, (middleId, FirstJoinerDate));
        await StoreLinkAsync(middleId, bottomId);

        var underTop = await ShouldGetSubsidiariesAsync(topId);
        var underMiddle = await ShouldGetSubsidiariesAsync(middleId);

        underTop.Select(subsidiary => subsidiary.Id).Should().Equal(middleId);
        underMiddle.Select(subsidiary => subsidiary.Id).Should().Equal(bottomId);
    }

    [Fact]
    public async Task SubsidiariesOfAnotherParent_ShouldNotBeListed()
    {
        var parentId = await CreateOrganisationAsync();
        var childId = await CreateOrganisationAsync();
        var otherParentId = await CreateOrganisationAsync();
        var otherChildId = await CreateOrganisationAsync();
        await ShouldAddAsync(parentId, (childId, FirstJoinerDate));
        await ShouldAddAsync(otherParentId, (otherChildId, FirstJoinerDate));

        var subsidiaries = await ShouldGetSubsidiariesAsync(parentId);

        subsidiaries.Select(subsidiary => subsidiary.Id).Should().Equal(childId);
    }

    [Fact]
    public async Task SubsidiaryMovedToAnotherParent_ShouldBeListedUnderTheNewParentOnly()
    {
        var firstParentId = await CreateOrganisationAsync();
        var secondParentId = await CreateOrganisationAsync();
        var childId = await CreateOrganisationAsync();
        await ShouldAddAsync(firstParentId, (childId, FirstJoinerDate));
        await ShouldAddAsync(secondParentId, (childId, LaterJoinerDate));

        var underFirst = await ShouldGetSubsidiariesAsync(firstParentId);
        var underSecond = await ShouldGetSubsidiariesAsync(secondParentId);

        underFirst.Should().BeEmpty();
        underSecond.Select(subsidiary => subsidiary.Id).Should().Equal(childId);
    }

    [Fact]
    public async Task SubsidiaryWithAFutureJoinerDate_ShouldNotBeListed()
    {
        var parentId = await CreateOrganisationAsync();
        var joinedId = await CreateOrganisationAsync();
        var joiningId = await CreateOrganisationAsync();
        var futureJoinerDate = DaysFromToday(10).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await ShouldAddAsync(parentId, (joinedId, FirstJoinerDate), (joiningId, futureJoinerDate));

        var subsidiaries = await ShouldGetSubsidiariesAsync(parentId);

        subsidiaries.Select(subsidiary => subsidiary.Id).Should().Equal(joinedId);
    }

    [Fact]
    public async Task LinkWithAValidTo_ShouldBeListedOnlyWhenItIsInTheFuture()
    {
        var parentId = await CreateOrganisationAsync();
        var endedId = await CreateOrganisationAsync();
        var endingId = await CreateOrganisationAsync();
        await StoreLinkAsync(parentId, endedId, DaysFromToday(-60), DaysFromToday(-10));
        await StoreLinkAsync(parentId, endingId, DaysFromToday(-60), DaysFromToday(10));

        var subsidiaries = await ShouldGetSubsidiariesAsync(parentId);

        subsidiaries.Select(subsidiary => subsidiary.Id).Should().Equal(endingId);
    }

    [Fact]
    public async Task ParentWhoseOnlyLinkIsNotActive_ShouldBeOkWithAnEmptyList()
    {
        var parentId = await CreateOrganisationAsync();
        await StoreLinkAsync(parentId, await CreateOrganisationAsync(), DaysFromToday(-60), DaysFromToday(-10));

        var response = await GetSubsidiariesAsync(parentId);
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK, content);
        content.Should().Be("""{"subsidiaries":[]}""");
    }

    [Fact]
    public async Task ParentWithNoLink_ShouldBeOkWithAnEmptyList()
    {
        var parentId = await CreateOrganisationAsync();

        var response = await GetSubsidiariesAsync(parentId);
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK, content);
        content.Should().Be("""{"subsidiaries":[]}""");
    }

    [Fact]
    public async Task UnknownParent_ShouldBeNotFoundWithEmptyBody()
    {
        var response = await GetSubsidiariesAsync(Guid.CreateVersion7());

        await ShouldBeEmptyAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ServiceInLowerCase_ShouldListTheSubsidiary()
    {
        var parentId = await CreateOrganisationAsync();
        var childId = await CreateOrganisationAsync();
        await ShouldAddAsync(parentId, (childId, FirstJoinerDate));

        var subsidiaries = await ShouldGetSubsidiariesAsync(parentId, "rpd");

        subsidiaries.Select(subsidiary => subsidiary.Id).Should().Equal(childId);
    }

    // The wasteService constraint matches no endpoint, so routing answers before the service is called
    [Fact]
    public async Task ServiceNotKnown_ShouldBeNotFoundWithEmptyBody()
    {
        var parentId = await CreateParentWithSubsidiaryAsync();

        var response = await GetSubsidiariesAsync(parentId, "dwt");

        await ShouldBeEmptyAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task NoCredentials_ShouldBeUnauthorizedWithEmptyBody()
    {
        var parentId = await CreateParentWithSubsidiaryAsync();
        using var client = CreateClient(null);

        var response = await GetSubsidiariesAsync(parentId, client: client);

        await ShouldBeEmptyAsync(response, HttpStatusCode.Unauthorized);
    }

    // See compose.yml: an OAuth client with the write scope only
    [Fact]
    public async Task WriteOnlyClient_ShouldBeForbiddenWithEmptyBody()
    {
        var parentId = await CreateParentWithSubsidiaryAsync();
        using var client = CreateClient("WriteOnlyOAuth");

        var response = await GetSubsidiariesAsync(parentId, client: client);

        await ShouldBeEmptyAsync(response, HttpStatusCode.Forbidden);
    }

    // v1 has no endpoint on this path, so routing finds none
    [Fact]
    public async Task Version2NotRequested_ShouldBeNotFoundWithEmptyBody()
    {
        var parentId = await CreateParentWithSubsidiaryAsync();

        var response = await GetSubsidiariesAsync(parentId, accept: null);

        await ShouldBeEmptyAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Version3Requested_ShouldBeNotAcceptable()
    {
        var parentId = await CreateParentWithSubsidiaryAsync();

        var response = await GetSubsidiariesAsync(parentId, accept: AcceptV3);
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotAcceptable, content);
        JsonNode.Parse(content)!["detail"]!.GetValue<string>().Should().Be("Unsupported API version");
    }

    private static Task<HttpResponseMessage> GetSubsidiariesAsync(
        Guid parentId,
        string service = WasteServiceCodes.Rpd,
        string? accept = AcceptV2,
        HttpClient? client = null
    ) =>
        SendAsync(
            HttpMethod.Get,
            Testing.Endpoints.Organisations.SubsidiariesGet(parentId.ToString(), service),
            accept: accept,
            client: client
        );

    private static async Task ShouldBeEmptyAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(expected, content);
        content.Should().BeEmpty();
    }

    // A parent with one subsidiary, so a refusal that let the request through would answer 200 with a list
    private static async Task<Guid> CreateParentWithSubsidiaryAsync()
    {
        var parentId = await CreateOrganisationAsync();
        await ShouldAddAsync(parentId, (await CreateOrganisationAsync(), FirstJoinerDate));

        return parentId;
    }

    private static async Task<OrganisationDetailsResponse[]> ShouldGetSubsidiariesAsync(
        Guid parentId,
        string service = WasteServiceCodes.Rpd
    )
    {
        var response = await GetSubsidiariesAsync(parentId, service);
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK, content);

        return (
            await response.Content.ReadFromJsonAsync<GetSubsidiariesResponse>(TestContext.Current.CancellationToken)
        )!.Subsidiaries;
    }

    private static async Task<OrganisationDetailsResponse> GetOrganisationAsync(Guid id)
    {
        var response = await SendAsync(HttpMethod.Get, Testing.Endpoints.Organisations.Get(id));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK, content);

        return (
            await response.Content.ReadFromJsonAsync<GetOrganisationDetailsResponse>(
                TestContext.Current.CancellationToken
            )
        )!
            .Organisations.Should()
            .ContainSingle()
            .Subject;
    }

    private static async Task ShouldAddAsync(Guid parentId, params (Guid OrganisationId, string JoinerDate)[] items)
    {
        var response = await AddAsync(parentId, WasteServiceCodes.Rpd, Subsidiaries(items));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Created, content);
    }

    // Stored directly, since spec 0013 makes the add refuse a link under a subsidiary (spec 0012, Decisions),
    // and the add cannot store a valid_to with no replacement
    private static async Task StoreLinkAsync(
        Guid parentId,
        Guid childId,
        DateOnly? validFrom = null,
        DateOnly? validTo = null
    )
    {
        await using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        context.Subsidiaries.Add(
            new Subsidiary
            {
                Id = Guid.CreateVersion7(),
                ParentOrganisationId = parentId,
                ChildOrganisationId = childId,
                Service = WasteServiceCodes.Rpd,
                ValidFrom = validFrom ?? DateOnly.Parse(FirstJoinerDate, CultureInfo.InvariantCulture),
                ValidTo = validTo,
            }
        );
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static DateOnly DaysFromToday(int days) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days);

    // Postgres orders uuid values by their bytes, which is the ordinal order of their lower-case text
    private static Guid[] InPostgresUuidOrder(params Guid[] ids) =>
        [.. ids.OrderBy(id => id.ToString(), StringComparer.Ordinal)];
}
