using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Defra.WasteOrganisations.Api.IntegrationTests.Scenarios;

// The v2 add-subsidiaries against stored links (spec 0010, Tests: Jira Scenarios 4 to 6, 9 and 10,
// and concurrent requests; spec 0013, Jira Scenarios 9 to 13; spec 0016, Jira Scenarios 1 to 5 and 10),
// against the Compose stack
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
        endedLink.CreatedAt.Should().Be(storedLink.CreatedAt);
        endedLink.UpdatedAt.Should().BeAfter(storedLink.UpdatedAt);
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

    [Fact]
    public async Task MoveWithASubsidiaryThatIsAParent_ShouldBeConflictAndChangeNoRow()
    {
        var oldParentId = await CreateOrganisationAsync();
        var newParentId = await CreateOrganisationAsync();
        var movedId = await CreateOrganisationAsync();
        var parentOfAnotherId = await CreateOrganisationAsync();
        var childOfThatParentId = await CreateOrganisationAsync();
        await ShouldAddAsync(oldParentId, Subsidiaries((movedId, EarlierDate)));
        await ShouldAddAsync(parentOfAnotherId, Subsidiaries((childOfThatParentId, EarlierDate)));
        var linksBefore = await StoredLinksOfChildrenAsync(movedId, parentOfAnotherId);

        var conflicts = await ShouldConflictAsync(
            newParentId,
            Subsidiaries((movedId, LaterDate), (parentOfAnotherId, LaterDate))
        );

        conflicts
            .Should()
            .Equal(
                new SubsidiaryConflictResponse
                {
                    OrganisationId = parentOfAnotherId,
                    Reason = "SUBSIDIARY_IS_PARENT",
                    ParentOrganisationId = null,
                }
            );
        var linksAfter = await StoredLinksOfChildrenAsync(movedId, parentOfAnotherId);
        linksAfter.Should().ContainSingle().And.BeEquivalentTo(linksBefore);
    }

    [Fact]
    public async Task SubsidiaryWhoseLinkWasEnded_ShouldBeAddedToAnotherParent()
    {
        var firstParentId = await CreateOrganisationAsync();
        var secondParentId = await CreateOrganisationAsync();
        var childId = await CreateOrganisationAsync();
        await ShouldAddAsync(firstParentId, Subsidiaries((childId, EarlierDate)));
        await EndCurrentLinkOfChildAsync(childId, LaterJoinerDate);

        var added = await ShouldAddAsync(secondParentId, Subsidiaries((childId, LaterDate)));

        added.Should().Equal(Response(childId, LaterJoinerDate, "CREATED"));
        var links = await StoredLinksOfChildAsync(childId);
        links.Should().HaveCount(2);
        ShouldBeTheOnlyCurrentLink(links, secondParentId, LaterJoinerDate);
    }

    [Theory]
    [InlineData(EarlierDate, LaterDate)]
    [InlineData(LaterDate, EarlierDate)]
    public async Task SubsidiaryOfAnotherParent_ShouldEndThatLinkAndBeCreatedUnderTheNewParent(
        string firstJoinerDate,
        string secondJoinerDate
    )
    {
        var firstParentId = await CreateOrganisationAsync();
        var secondParentId = await CreateOrganisationAsync();
        var childId = await CreateOrganisationAsync();
        await ShouldAddAsync(firstParentId, Subsidiaries((childId, firstJoinerDate)));
        await SetExternalIdOfCurrentLinkAsync(childId, "EXT-FIRST-PARENT");
        var secondDate = DateOnly.Parse(secondJoinerDate, CultureInfo.InvariantCulture);

        var added = await ShouldAddAsync(secondParentId, Subsidiaries((childId, secondJoinerDate)));

        added.Should().Equal(Response(childId, secondDate, "CREATED"));
        var links = await StoredLinksOfChildAsync(childId);
        links.Should().HaveCount(2);
        var firstParentLink = links.Single(link => link.ParentOrganisationId == firstParentId);
        firstParentLink.ValidTo.Should().Be(LaterJoinerDate);
        firstParentLink.ExternalSubsidiaryId.Should().Be("EXT-FIRST-PARENT");
        ShouldBeTheOnlyCurrentLink(links, secondParentId, secondDate);
        links.Single(link => link.ValidTo is null).ExternalSubsidiaryId.Should().BeNull();
    }

    [Fact]
    public async Task ParentAddedUnderItsOwnSubsidiary_ShouldBeConflictAndStoreNoRow()
    {
        var firstId = await CreateOrganisationAsync();
        var secondId = await CreateOrganisationAsync();
        await ShouldAddAsync(secondId, Subsidiaries((firstId, EarlierDate)));

        var conflicts = await ShouldConflictAsync(firstId, Subsidiaries((secondId, EarlierDate)));

        conflicts
            .Should()
            .Equal(
                new SubsidiaryConflictResponse
                {
                    OrganisationId = secondId,
                    Reason = "PARENT_IS_SUBSIDIARY",
                    ParentOrganisationId = secondId,
                }
            );
        (await StoredLinksOfParentAsync(firstId)).Should().BeEmpty();
        (await StoredLinksOfChildAsync(secondId)).Should().BeEmpty();
    }

    [Fact]
    public async Task SubsidiaryAddedUnderASubsidiary_ShouldBeConflictNamingTheParentOfTheParentAndStoreNoRow()
    {
        var topId = await CreateOrganisationAsync();
        var middleId = await CreateOrganisationAsync();
        var bottomId = await CreateOrganisationAsync();
        await ShouldAddAsync(topId, Subsidiaries((middleId, EarlierDate)));

        var conflicts = await ShouldConflictAsync(middleId, Subsidiaries((bottomId, EarlierDate)));

        conflicts
            .Should()
            .Equal(
                new SubsidiaryConflictResponse
                {
                    OrganisationId = bottomId,
                    Reason = "PARENT_IS_SUBSIDIARY",
                    ParentOrganisationId = topId,
                }
            );
        (await StoredLinksOfChildAsync(bottomId)).Should().BeEmpty();
    }

    [Fact]
    public async Task ParentAddedUnderAnotherParent_ShouldBeConflictWithoutAParentIdAndStoreNoRow()
    {
        var parentId = await CreateOrganisationAsync();
        var childId = await CreateOrganisationAsync();
        var newParentId = await CreateOrganisationAsync();
        await ShouldAddAsync(parentId, Subsidiaries((childId, EarlierDate)));

        var conflicts = await ShouldConflictAsync(newParentId, Subsidiaries((parentId, EarlierDate)));

        conflicts
            .Should()
            .Equal(
                new SubsidiaryConflictResponse
                {
                    OrganisationId = parentId,
                    Reason = "SUBSIDIARY_IS_PARENT",
                    ParentOrganisationId = null,
                }
            );
        (await StoredLinksOfChildAsync(parentId)).Should().BeEmpty();
    }

    [Fact]
    public async Task SubsidiaryWhoseLinkEndsAfterTheJoinerDate_ShouldEndThatLinkOnTheJoinerDateAndBeCreated()
    {
        var firstParentId = await CreateOrganisationAsync();
        var secondParentId = await CreateOrganisationAsync();
        var childId = await CreateOrganisationAsync();
        var joinerDate = new DateOnly(2026, 2, 1);
        await ShouldAddAsync(firstParentId, Subsidiaries((childId, "2026-01-01")));
        await EndCurrentLinkOfChildAsync(childId, new DateOnly(2026, 3, 1));

        var added = await ShouldAddAsync(secondParentId, Subsidiaries((childId, "2026-02-01")));

        added.Should().Equal(Response(childId, joinerDate, "CREATED"));
        var links = await StoredLinksOfChildAsync(childId);
        links.Should().HaveCount(2);
        links.Single(link => link.ParentOrganisationId == firstParentId).ValidTo.Should().Be(joinerDate);
        ShouldBeTheOnlyCurrentLink(links, secondParentId, joinerDate);
    }

    [Fact]
    public async Task SubsidiaryAddedUnderAParentWhoseLinkEndedOnTheJoinerDate_ShouldBeCreated()
    {
        var topId = await CreateOrganisationAsync();
        var middleId = await CreateOrganisationAsync();
        var bottomId = await CreateOrganisationAsync();
        await ShouldAddAsync(topId, Subsidiaries((middleId, "2026-01-01")));
        await EndCurrentLinkOfChildAsync(middleId, new DateOnly(2026, 3, 1));

        var added = await ShouldAddAsync(middleId, Subsidiaries((bottomId, "2026-03-01")));

        added.Should().Equal(Response(bottomId, new DateOnly(2026, 3, 1), "CREATED"));
        ShouldBeTheOnlyCurrentLink(await StoredLinksOfChildAsync(bottomId), middleId, new DateOnly(2026, 3, 1));
    }

    [Fact]
    public async Task JoinerDateCorrectedLaterThenEarlier_ShouldLeaveNoTwoRecordsOnTheSameDate()
    {
        var parentId = await CreateOrganisationAsync();
        var childId = await CreateOrganisationAsync();
        var correctedJoinerDate = new DateOnly(2026, 9, 15);

        var created = await ShouldAddAsync(parentId, Subsidiaries((childId, EarlierDate)));
        var movedLater = await ShouldAddAsync(parentId, Subsidiaries((childId, LaterDate)));
        var movedEarlier = await ShouldAddAsync(parentId, Subsidiaries((childId, "2026-09-15")));

        created.Should().Equal(Response(childId, EarlierJoinerDate, "CREATED"));
        movedLater.Should().Equal(Response(childId, LaterJoinerDate, "UPDATED"));
        movedEarlier.Should().Equal(Response(childId, correctedJoinerDate, "UPDATED"));
        var links = await StoredLinksOfChildAsync(childId);
        links.Should().OnlyContain(link => link.ParentOrganisationId == parentId);
        links
            .OrderBy(link => link.ValidFrom)
            .Select(link => (link.ValidFrom, link.ValidTo))
            .Should()
            .Equal(
                (EarlierJoinerDate, correctedJoinerDate),
                (correctedJoinerDate, (DateOnly?)null),
                (LaterJoinerDate, LaterJoinerDate)
            );
    }

    [Fact]
    public async Task TenConcurrentIdenticalRequests_ShouldAllSucceedAndStoreOneLink()
    {
        var parentId = await CreateOrganisationAsync();
        var childId = await CreateOrganisationAsync();
        var body = Subsidiaries((childId, EarlierDate));

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => AddAsync(parentId, WasteServiceCodes.Rpd, body))
        );

        var statuses = new List<string>();
        foreach (var response in responses)
            statuses.Add((await ShouldBeAddedAsync(response)).Single().Status);
        statuses.Should().BeEquivalentTo(["CREATED", .. Enumerable.Repeat("UNCHANGED", 9)]);
        var links = await StoredLinksOfChildAsync(childId);
        links.Should().ContainSingle();
        ShouldBeTheOnlyCurrentLink(links, parentId, EarlierJoinerDate);
    }

    [Fact]
    public async Task OneSubsidiaryAddedToTwoParentsConcurrently_ShouldBothBeCreatedAndLeaveOneCurrentLink()
    {
        var oldParentId = await CreateOrganisationAsync();
        var firstParentId = await CreateOrganisationAsync();
        var secondParentId = await CreateOrganisationAsync();
        var childId = await CreateOrganisationAsync();
        await ShouldAddAsync(oldParentId, Subsidiaries((childId, EarlierDate)));
        var body = Subsidiaries((childId, LaterDate));

        var responses = await Task.WhenAll(
            AddAsync(firstParentId, WasteServiceCodes.Rpd, body),
            AddAsync(secondParentId, WasteServiceCodes.Rpd, body)
        );

        foreach (var response in responses)
            (await ShouldBeAddedAsync(response)).Should().Equal(Response(childId, LaterJoinerDate, "CREATED"));
        var links = await StoredLinksOfChildAsync(childId);
        links.Single(link => link.ParentOrganisationId == oldParentId).ValidTo.Should().Be(LaterJoinerDate);
        var newLinks = links.Where(link => link.ParentOrganisationId != oldParentId).ToList();
        newLinks.Select(link => link.ParentOrganisationId).Should().BeEquivalentTo([firstParentId, secondParentId]);
        newLinks.Select(link => link.ValidTo).Should().BeEquivalentTo([null, (DateOnly?)LaterJoinerDate]);
    }

    // The uncommitted link holds the request's insert after its ended-link save, so the commit
    // makes the second save of the request's transaction break ux_subsidiary_current
    [Fact]
    public async Task DateChangeWithARacedNewSubsidiary_ShouldUpdateAndEndTheRacedLink()
    {
        var firstParentId = await CreateOrganisationAsync();
        var secondParentId = await CreateOrganisationAsync();
        var redatedId = await CreateOrganisationAsync();
        var racedId = await CreateOrganisationAsync();
        await ShouldAddAsync(firstParentId, Subsidiaries((redatedId, EarlierDate)));

        await using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        Task<HttpResponseMessage>? request = null;
        await context
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(
                async token =>
                {
                    await using var transaction = await context.Database.BeginTransactionAsync(token);
                    context.Subsidiaries.Add(
                        new Subsidiary
                        {
                            Id = Guid.CreateVersion7(),
                            ParentOrganisationId = secondParentId,
                            ChildOrganisationId = racedId,
                            Service = WasteServiceCodes.Rpd,
                            ValidFrom = EarlierJoinerDate,
                        }
                    );
                    await context.SaveChangesAsync(token);

                    request = AddAsync(
                        firstParentId,
                        WasteServiceCodes.Rpd,
                        Subsidiaries((redatedId, LaterDate), (racedId, EarlierDate))
                    );
                    await WaitUntilASubsidiaryInsertWaitsForALockAsync(request);
                    await transaction.CommitAsync(token);
                },
                TestContext.Current.CancellationToken
            );

        (await ShouldBeAddedAsync(await request!))
            .Should()
            .Equal(Response(redatedId, LaterJoinerDate, "UPDATED"), Response(racedId, EarlierJoinerDate, "CREATED"));
        var racedLinks = await StoredLinksOfChildAsync(racedId);
        racedLinks.Single(link => link.ParentOrganisationId == secondParentId).ValidTo.Should().Be(EarlierJoinerDate);
        ShouldBeTheOnlyCurrentLink(racedLinks, firstParentId, EarlierJoinerDate);
    }

    private static async Task<SubsidiaryResponse[]> ShouldAddAsync(Guid parentId, object body) =>
        await ShouldBeAddedAsync(await AddAsync(parentId, WasteServiceCodes.Rpd, body));

    private static async Task<SubsidiaryResponse[]> ShouldBeAddedAsync(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Created, content);
        response.Headers.Location.Should().BeNull();
        var added = await response.Content.ReadFromJsonAsync<AddSubsidiariesResponse>(
            TestContext.Current.CancellationToken
        );

        return added!.Subsidiaries;
    }

    private static async Task<SubsidiaryConflictResponse[]> ShouldConflictAsync(Guid parentId, object body) =>
        await ShouldBeConflictAsync(await AddAsync(parentId, WasteServiceCodes.Rpd, body));

    private static async Task<SubsidiaryConflictResponse[]> ShouldBeConflictAsync(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict, content);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        response.Headers.Location.Should().BeNull();
        var problem = await response.Content.ReadFromJsonAsync<ConflictProblem>(TestContext.Current.CancellationToken);

        return problem!.Subsidiaries;
    }

    private static Task<List<Subsidiary>> StoredLinksOfChildrenAsync(params Guid[] childIds) =>
        StoredLinksAsync(link => childIds.Contains(link.ChildOrganisationId));

    private static async Task EndCurrentLinkOfChildAsync(Guid childId, DateOnly validTo)
    {
        await using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        var currentLink = await context.Subsidiaries.SingleAsync(
            link => link.ChildOrganisationId == childId && link.ValidTo == null,
            TestContext.Current.CancellationToken
        );
        currentLink.ValidTo = validTo;
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task SetExternalIdOfCurrentLinkAsync(Guid childId, string externalSubsidiaryId)
    {
        await using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        var currentLink = await context.Subsidiaries.SingleAsync(
            link => link.ChildOrganisationId == childId && link.ValidTo == null,
            TestContext.Current.CancellationToken
        );
        currentLink.ExternalSubsidiaryId = externalSubsidiaryId;
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    // Reads pg_stat_activity on its own connection: a transaction sees one snapshot of it
    private static async Task WaitUntilASubsidiaryInsertWaitsForALockAsync(Task request)
    {
        await using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!request.IsCompleted && DateTime.UtcNow < deadline)
        {
            var waitingInserts = await context
                .Database.SqlQuery<int>(
                    $"""
                    SELECT count(*)::int AS "Value" FROM pg_stat_activity
                    WHERE pid <> pg_backend_pid() AND wait_event_type = 'Lock'
                    AND query LIKE '%INSERT INTO subsidiary%'
                    """
                )
                .SingleAsync(TestContext.Current.CancellationToken);
            if (waitingInserts > 0)
                return;

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.Fail("No INSERT INTO subsidiary waited for a lock before the request ended or timed out");
    }

    private sealed record ConflictProblem(SubsidiaryConflictResponse[] Subsidiaries);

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
