using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;

namespace Defra.WasteOrganisations.Api.IntegrationTests.Scenarios;

// The v2 add-subsidiaries for a subsidiary that already has a current link (spec 0010, Tests:
// Jira Scenarios 4 to 6), against the Compose stack
public class AddSubsidiariesExistingLinkTests : AddSubsidiariesTestBase
{
    private const string EarlierDate = "2026-09-01";
    private const string LaterDate = "2026-10-15";

    private static readonly DateOnly EarlierJoinerDate = new(2026, 9, 1);
    private static readonly DateOnly LaterJoinerDate = new(2026, 10, 15);

    [Fact]
    public async Task SameRequestTwice_ShouldBeUnchangedAndChangeNoRow()
    {
        var parentId = await CreateOrganisationAsync();
        var firstId = await CreateOrganisationAsync();
        var secondId = await CreateOrganisationAsync();
        var body = Subsidiaries((firstId, EarlierDate), (secondId, LaterDate));
        await ShouldAddAsync(parentId, body);
        var linksBefore = await StoredLinksOfParentAsync(parentId);

        var added = await ShouldAddAsync(parentId, body);

        added
            .Should()
            .Equal(Response(firstId, EarlierJoinerDate, "UNCHANGED"), Response(secondId, LaterJoinerDate, "UNCHANGED"));
        var linksAfter = await StoredLinksOfParentAsync(parentId);
        linksAfter.Should().HaveCount(2).And.BeEquivalentTo(linksBefore);
    }

    [Fact]
    public async Task LaterJoinerDate_ShouldEndTheStoredLinkOnThatDateAndStoreANewOne()
    {
        var parentId = await CreateOrganisationAsync();
        var childId = await CreateOrganisationAsync();
        await ShouldAddAsync(parentId, Subsidiaries((childId, EarlierDate)));
        var storedLink = (await StoredLinksOfChildAsync(childId)).Single();

        var added = await ShouldAddAsync(parentId, Subsidiaries((childId, LaterDate)));

        added.Should().Equal(Response(childId, LaterJoinerDate, "UPDATED"));
        var links = await StoredLinksOfChildAsync(childId);
        links.Should().HaveCount(2);
        var endedLink = links.Single(link => link.Id == storedLink.Id);
        endedLink.ValidFrom.Should().Be(EarlierJoinerDate);
        endedLink.ValidTo.Should().Be(LaterJoinerDate);
        ShouldBeTheOnlyCurrentLink(links, parentId, LaterJoinerDate);
    }

    // The ended record keeps its own valid_from as its valid_to, so no record ends before it starts
    [Fact]
    public async Task EarlierJoinerDate_ShouldEndTheStoredLinkOnItsOwnValidFromAndStoreANewOne()
    {
        var parentId = await CreateOrganisationAsync();
        var childId = await CreateOrganisationAsync();
        await ShouldAddAsync(parentId, Subsidiaries((childId, LaterDate)));
        var storedLink = (await StoredLinksOfChildAsync(childId)).Single();

        var added = await ShouldAddAsync(parentId, Subsidiaries((childId, EarlierDate)));

        added.Should().Equal(Response(childId, EarlierJoinerDate, "UPDATED"));
        var links = await StoredLinksOfChildAsync(childId);
        links.Should().HaveCount(2);
        var endedLink = links.Single(link => link.Id == storedLink.Id);
        endedLink.ValidFrom.Should().Be(LaterJoinerDate);
        endedLink.ValidTo.Should().Be(LaterJoinerDate);
        ShouldBeTheOnlyCurrentLink(links, parentId, EarlierJoinerDate);
    }

    [Fact]
    public async Task NewUnchangedAndRedatedSubsidiaries_ShouldEachGetTheirStatusInRequestOrder()
    {
        var parentId = await CreateOrganisationAsync();
        var newId = await CreateOrganisationAsync();
        var unchangedId = await CreateOrganisationAsync();
        var redatedId = await CreateOrganisationAsync();
        await ShouldAddAsync(parentId, Subsidiaries((unchangedId, EarlierDate), (redatedId, EarlierDate)));

        var added = await ShouldAddAsync(
            parentId,
            Subsidiaries((newId, EarlierDate), (unchangedId, EarlierDate), (redatedId, LaterDate))
        );

        added
            .Should()
            .Equal(
                Response(newId, EarlierJoinerDate, "CREATED"),
                Response(unchangedId, EarlierJoinerDate, "UNCHANGED"),
                Response(redatedId, LaterJoinerDate, "UPDATED")
            );
        var links = await StoredLinksOfParentAsync(parentId);
        links.Should().HaveCount(4);
        ShouldBeTheOnlyCurrentLink(
            links.Where(link => link.ChildOrganisationId == redatedId),
            parentId,
            LaterJoinerDate
        );
    }

    private static async Task<SubsidiaryResponse[]> ShouldAddAsync(Guid parentId, object body)
    {
        var response = await AddAsync(parentId, WasteServiceCodes.Rpd, body);
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Created, content);
        response.Headers.Location.Should().BeNull();
        var added = await response.Content.ReadFromJsonAsync<AddSubsidiariesResponse>(
            TestContext.Current.CancellationToken
        );

        return added!.Subsidiaries;
    }

    private static SubsidiaryResponse Response(Guid organisationId, DateOnly joinerDate, string status) =>
        new()
        {
            OrganisationId = organisationId,
            JoinerDate = joinerDate,
            Status = status,
        };

    private static void ShouldBeTheOnlyCurrentLink(IEnumerable<Subsidiary> links, Guid parentId, DateOnly joinerDate)
    {
        var currentLink = links.Where(link => link.ValidTo is null).Should().ContainSingle().Subject;
        currentLink.ParentOrganisationId.Should().Be(parentId);
        currentLink.Service.Should().Be(WasteServiceCodes.Rpd);
        currentLink.ValidFrom.Should().Be(joinerDate);
    }
}
