using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Services;
using Defra.WasteOrganisations.Api.Utils;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Npgsql;
using NSubstitute;

namespace Defra.WasteOrganisations.Api.Tests.Services;

// The context is built on the Npgsql provider without a database, as in PostgresOrganisationServiceTests:
// adding opens no connection, the save is faked and the look-ups are stubbed. Api.IntegrationTests
// prove the queries and the rows against Postgres
public class SubsidiaryServiceTests
{
    private const string Service = WasteServiceCodes.Rpd;

    private static readonly Guid ParentId = Guid.CreateVersion7();
    private static readonly DateOnly FirstJoinerDate = new(2026, 9, 1);
    private static readonly DateOnly SecondJoinerDate = new(2025, 4, 30);
    private static readonly DateOnly LondonDate = new(2026, 7, 1);
    private const string ExternalSubsidiaryId = "SUB-0001";

    private FakeContext Context { get; } = new();
    private RecordingLogger Logger { get; } = new();
    private TestService Subject { get; }

    public SubsidiaryServiceTests() => Subject = new TestService(Context, Logger);

    [Fact]
    public async Task AddAsync_WhenTheParentIsMissing_ShouldGiveParentOrganisationNotFoundAndSaveNothing()
    {
        Subject.ParentExists = false;
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);

        var result = await AddAsync(subsidiaries);

        result.Should().BeOfType<ParentOrganisationNotFound>();
        Context.Saves.Should().BeEmpty();
        Context.ChangeTracker.Entries().Should().BeEmpty();
        Logger.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task AddAsync_WhenTheParentAndASubsidiaryAreMissing_ShouldGiveParentOrganisationNotFound()
    {
        Subject.ParentExists = false;
        IReadOnlyList<SubsidiaryToAdd> subsidiaries = [new(Guid.CreateVersion7(), FirstJoinerDate)];

        var result = await AddAsync(subsidiaries);

        result.Should().BeOfType<ParentOrganisationNotFound>();
        Context.Saves.Should().BeEmpty();
    }

    [Fact]
    public async Task AddAsync_WhenOneOfTwoSubsidiariesIsMissing_ShouldGiveThatIdOnlyAndSaveNothing()
    {
        var missingId = Guid.CreateVersion7();
        var stored = StoredSubsidiaries(SecondJoinerDate);
        IReadOnlyList<SubsidiaryToAdd> subsidiaries = [new(missingId, FirstJoinerDate), .. stored];

        var result = await AddAsync(subsidiaries);

        result.Should().BeOfType<SubsidiaryOrganisationsNotFound>().Which.OrganisationIds.Should().Equal(missingId);
        Context.Saves.Should().BeEmpty();
        Context.ChangeTracker.Entries().Should().BeEmpty();
        Logger.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task AddAsync_WhenSubsidiariesAreMissing_ShouldGiveTheirIdsInRequestOrder()
    {
        var firstMissingId = Guid.CreateVersion7();
        var secondMissingId = Guid.CreateVersion7();
        var stored = StoredSubsidiaries(FirstJoinerDate);
        IReadOnlyList<SubsidiaryToAdd> subsidiaries =
        [
            new(secondMissingId, FirstJoinerDate),
            .. stored,
            new(firstMissingId, SecondJoinerDate),
        ];

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiaryOrganisationsNotFound>()
            .Which.OrganisationIds.Should()
            .Equal(secondMissingId, firstMissingId);
    }

    [Fact]
    public async Task AddAsync_WithTwoNewLinks_ShouldSaveOnceTwoAddedRowsWithTheRequestValues()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, SecondJoinerDate);

        await AddAsync(subsidiaries);

        var save = Context.Saves.Should().ContainSingle().Subject;
        save.Should().HaveCount(2).And.OnlyContain(entry => entry.State == EntityState.Added);
        save.Select(entry => entry.Link)
            .Should()
            .SatisfyRespectively(
                link => ShouldBeNewLink(link, subsidiaries[0]),
                link => ShouldBeNewLink(link, subsidiaries[1])
            );
    }

    [Fact]
    public async Task AddAsync_WithTwoNewLinks_ShouldGiveTheSavedLinksAsCreatedInRequestOrder()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, SecondJoinerDate);

        var result = await AddAsync(subsidiaries);

        var added = result.Should().BeOfType<SubsidiariesAdded>().Subject.Subsidiaries;
        added.Should().OnlyContain(subsidiary => subsidiary.Status == SubsidiaryStatus.Created);
        added
            .Select(subsidiary => subsidiary.Link.ChildOrganisationId)
            .Should()
            .Equal(subsidiaries.Select(subsidiary => subsidiary.OrganisationId));
        added.Select(subsidiary => subsidiary.Link.Id).Should().OnlyHaveUniqueItems().And.NotContain(Guid.Empty);
        added
            .Select(subsidiary => subsidiary.Link)
            .Should()
            .Equal(Context.Saves.Single().Select(entry => entry.Link), ReferenceEquals);
    }

    [Fact]
    public async Task AddAsync_WithTwoNewLinks_ShouldLogOneInformationEntryWithTheParentServiceAndCount()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, SecondJoinerDate);

        await AddAsync(subsidiaries);

        var entry = Logger.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Information);
        entry.Message.Should().Contain(ParentId.ToString()).And.Contain($"'{Service}'").And.Contain("Linked 2 ");
        entry
            .Message.Should()
            .NotContain(subsidiaries[0].OrganisationId.ToString())
            .And.NotContain(subsidiaries[1].OrganisationId.ToString());
    }

    [Fact]
    public async Task AddAsync_WhenLinkedWithTheSameDate_ShouldGiveTheStoredLinkAsUnchangedAndSaveNothing()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, SecondJoinerDate);
        var storedLinks = subsidiaries.Select(subsidiary => StoredLink(subsidiary, ParentId)).ToList();
        Subject.SubsidiaryLinkLookups.Enqueue(storedLinks);

        var result = await AddAsync(subsidiaries);

        var added = result.Should().BeOfType<SubsidiariesAdded>().Subject.Subsidiaries;
        added.Should().OnlyContain(subsidiary => subsidiary.Status == SubsidiaryStatus.Unchanged);
        added.Select(subsidiary => subsidiary.Link).Should().Equal(storedLinks, ReferenceEquals);
        Context.Saves.Should().BeEmpty();
        Context.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task AddAsync_WhenTheOnlyLinkOfThisParentHasEnded_ShouldGiveCreated()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var endedLink = StoredLink(subsidiaries[0], ParentId);
        endedLink.ValidFrom = FirstJoinerDate.AddDays(-60);
        endedLink.ValidTo = FirstJoinerDate.AddDays(-30);
        Subject.SubsidiaryLinkLookups.Enqueue([endedLink]);

        var result = await AddAsync(subsidiaries);

        var added = result.Should().BeOfType<SubsidiariesAdded>().Subject.Subsidiaries.Should().ContainSingle().Subject;
        added.Status.Should().Be(SubsidiaryStatus.Created);
        ShouldBeNewLink(added.Link, subsidiaries[0]);
    }

    [Fact]
    public async Task AddAsync_WhenLinkedWithTheSameDate_ShouldLogTheCountOfTheRequest()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, SecondJoinerDate);
        Subject.SubsidiaryLinkLookups.Enqueue([StoredLink(subsidiaries[1], ParentId)]);

        await AddAsync(subsidiaries);

        var entry = Logger.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Information);
        entry.Message.Should().Contain("Linked 2 ").And.Contain(ParentId.ToString()).And.Contain($"'{Service}'");
    }

    [Fact]
    public async Task AddAsync_WhenLinkedWithTheSameDate_ShouldSaveOnlyTheNewLinksAndKeepRequestOrder()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, SecondJoinerDate, FirstJoinerDate);
        var storedLink = StoredLink(subsidiaries[1], ParentId);
        Subject.SubsidiaryLinkLookups.Enqueue([storedLink]);

        var result = await AddAsync(subsidiaries);

        var added = result.Should().BeOfType<SubsidiariesAdded>().Subject.Subsidiaries;
        added
            .Select(subsidiary => subsidiary.Status)
            .Should()
            .Equal(SubsidiaryStatus.Created, SubsidiaryStatus.Unchanged, SubsidiaryStatus.Created);
        added[1].Link.Should().BeSameAs(storedLink);
        var save = Context.Saves.Should().ContainSingle().Subject;
        save.Should().OnlyContain(entry => entry.State == EntityState.Added);
        save.Select(entry => entry.Link).Should().Equal([added[0].Link, added[2].Link], ReferenceEquals);
    }

    [Fact]
    public async Task AddAsync_WhenLinkedWithALaterDate_ShouldGiveANewLinkAsUpdatedThatKeepsTheExternalId()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var storedLink = StoredLink(new(subsidiaries[0].OrganisationId, SecondJoinerDate), ParentId);
        storedLink.ExternalSubsidiaryId = ExternalSubsidiaryId;
        Subject.SubsidiaryLinkLookups.Enqueue([storedLink]);

        var result = await AddAsync(subsidiaries);

        var updated = result.Should().BeOfType<SubsidiariesAdded>().Which.Subsidiaries.Should().ContainSingle().Subject;
        updated.Status.Should().Be(SubsidiaryStatus.Updated);
        updated.Link.Should().NotBeSameAs(storedLink);
        updated.Link.Id.Should().NotBe(storedLink.Id);
        updated.Link.ExternalSubsidiaryId.Should().Be(ExternalSubsidiaryId);
        updated.Link.ValidFrom.Should().Be(FirstJoinerDate);
    }

    [Fact]
    public async Task AddAsync_WhenLinkedWithALaterDate_ShouldFirstSaveTheStoredLinkEndedOnThatDate()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var storedLink = StoredLink(new(subsidiaries[0].OrganisationId, SecondJoinerDate), ParentId);
        Subject.SubsidiaryLinkLookups.Enqueue([storedLink]);

        await AddAsync(subsidiaries);

        Context.Saves.Should().HaveCount(2);
        Context.Saves[0].Should().Equal((storedLink, EntityState.Modified));
        storedLink.ValidTo.Should().Be(FirstJoinerDate);
        storedLink.ValidFrom.Should().Be(SecondJoinerDate);
    }

    [Fact]
    public async Task AddAsync_WhenLinkedWithALaterDate_ShouldThenSaveTheNewLinkInOneTransaction()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var storedLink = StoredLink(new(subsidiaries[0].OrganisationId, SecondJoinerDate), ParentId);
        storedLink.ExternalSubsidiaryId = ExternalSubsidiaryId;
        Subject.SubsidiaryLinkLookups.Enqueue([storedLink]);

        var result = await AddAsync(subsidiaries);

        var newLink = result.Should().BeOfType<SubsidiariesAdded>().Which.Subsidiaries.Single().Link;
        Context.Saves.Should().HaveCount(2);
        Changes(Context.Saves[1]).Should().Equal((newLink, EntityState.Added));
        newLink.Id.Version.Should().Be(7);
        newLink.ParentOrganisationId.Should().Be(ParentId);
        newLink.ChildOrganisationId.Should().Be(subsidiaries[0].OrganisationId);
        newLink.Service.Should().Be(Service);
        newLink.ValidFrom.Should().Be(FirstJoinerDate);
        newLink.ValidTo.Should().BeNull();
        newLink.ExternalSubsidiaryId.Should().Be(ExternalSubsidiaryId);
        Subject.TransactionCalls.Should().Be(1);
        Subject.SavesInTransaction.Should().Be(2);
    }

    [Fact]
    public async Task AddAsync_WhenTheStrategyRunsTheSavesAgain_ShouldSendBothSavesInFull()
    {
        Subject.SaveRuns = 2;
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var storedLink = StoredLink(new(subsidiaries[0].OrganisationId, SecondJoinerDate), ParentId);
        Subject.SubsidiaryLinkLookups.Enqueue([storedLink]);

        var result = await AddAsync(subsidiaries);

        var newLink = result.Should().BeOfType<SubsidiariesAdded>().Which.Subsidiaries.Single().Link;
        Context.Saves.Should().HaveCount(4);
        Changes(Context.Saves[2]).Should().Equal((storedLink, EntityState.Modified));
        Changes(Context.Saves[3]).Should().Equal((newLink, EntityState.Added));
        storedLink.ValidTo.Should().Be(FirstJoinerDate);
    }

    [Fact]
    public async Task AddAsync_WhenLinkedWithAnEarlierDate_ShouldEndTheStoredLinkOnItsOwnValidFrom()
    {
        var subsidiaries = StoredSubsidiaries(SecondJoinerDate);
        var storedLink = StoredLink(new(subsidiaries[0].OrganisationId, FirstJoinerDate), ParentId);
        Subject.SubsidiaryLinkLookups.Enqueue([storedLink]);

        var result = await AddAsync(subsidiaries);

        var updated = result.Should().BeOfType<SubsidiariesAdded>().Which.Subsidiaries.Should().ContainSingle().Subject;
        updated.Status.Should().Be(SubsidiaryStatus.Updated);
        Context.Saves.Should().HaveCount(2);
        Context.Saves[0].Should().Equal((storedLink, EntityState.Modified));
        storedLink.ValidTo.Should().Be(FirstJoinerDate);
        storedLink.ValidFrom.Should().Be(FirstJoinerDate);
        Changes(Context.Saves[1]).Should().Equal((updated.Link, EntityState.Added));
        updated.Link.ValidFrom.Should().Be(SecondJoinerDate).And.BeBefore(storedLink.ValidFrom);
        updated.Link.ValidTo.Should().BeNull();
        Subject.TransactionCalls.Should().Be(1);
    }

    [Fact]
    public async Task AddAsync_WhenLinksAreCreatedUnchangedAndUpdated_ShouldEndFirstThenAddInOneTransaction()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, SecondJoinerDate, FirstJoinerDate);
        var unchangedLink = StoredLink(subsidiaries[1], ParentId);
        var endedLink = StoredLink(new(subsidiaries[2].OrganisationId, SecondJoinerDate), ParentId);
        Subject.SubsidiaryLinkLookups.Enqueue([unchangedLink, endedLink]);

        var result = await AddAsync(subsidiaries);

        var added = result.Should().BeOfType<SubsidiariesAdded>().Subject.Subsidiaries;
        added
            .Select(subsidiary => subsidiary.Status)
            .Should()
            .Equal(SubsidiaryStatus.Created, SubsidiaryStatus.Unchanged, SubsidiaryStatus.Updated);
        Context.Saves.Should().HaveCount(2);
        Context.Saves[0].Should().Equal((endedLink, EntityState.Modified));
        Changes(Context.Saves[1])
            .Should()
            .Equal((added[0].Link, EntityState.Added), (added[2].Link, EntityState.Added));
        unchangedLink.ValidTo.Should().BeNull();
        Subject.TransactionCalls.Should().Be(1);
        Subject.SavesInTransaction.Should().Be(2);
    }

    [Fact]
    public async Task AddAsync_WithoutAnUpdatedLink_ShouldSaveOnceWithoutATransaction()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, SecondJoinerDate);
        Subject.SubsidiaryLinkLookups.Enqueue([StoredLink(subsidiaries[1], ParentId)]);

        await AddAsync(subsidiaries);

        Context.Saves.Should().ContainSingle();
        Subject.TransactionCalls.Should().Be(0);
        Subject.SavesInTransaction.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AddAsync_WhenAnEndedRecordOfThisParentOverlaps_ShouldEndItOnTheJoinerDate(
        bool theItemHasACurrentLink
    )
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var childId = subsidiaries[0].OrganisationId;
        var currentLinkFrom = FirstJoinerDate.AddDays(20);
        var endedRecord = EndedLink(childId, ParentId, FirstJoinerDate.AddDays(-60), currentLinkFrom);
        List<Subsidiary> storedLinks = [endedRecord];
        if (theItemHasACurrentLink)
            storedLinks.Add(StoredLink(new(childId, currentLinkFrom), ParentId));
        Subject.SubsidiaryLinkLookups.Enqueue(storedLinks);

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiariesAdded>()
            .Which.Subsidiaries.Should()
            .ContainSingle()
            .Which.Status.Should()
            .Be(theItemHasACurrentLink ? SubsidiaryStatus.Updated : SubsidiaryStatus.Created);
        Context.Saves[0].Should().OnlyContain(entry => entry.State == EntityState.Modified);
        Context.Saves[0].Select(entry => entry.Link).Should().Equal(storedLinks, ReferenceEquals);
        endedRecord.ValidTo.Should().Be(FirstJoinerDate);
        endedRecord.ValidFrom.Should().Be(FirstJoinerDate.AddDays(-60));
    }

    [Fact]
    public async Task AddAsync_WhenAnEndedRecordOfThisParentOverlaps_ShouldEndItOnItsOwnValidFromWhenThatIsLater()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var validFrom = FirstJoinerDate.AddDays(10);
        var endedRecord = EndedLink(subsidiaries[0].OrganisationId, ParentId, validFrom, FirstJoinerDate.AddDays(30));
        Subject.SubsidiaryLinkLookups.Enqueue([endedRecord]);

        await AddAsync(subsidiaries);

        Context.Saves[0].Should().Equal((endedRecord, EntityState.Modified));
        endedRecord.ValidTo.Should().Be(validFrom);
        endedRecord.ValidFrom.Should().Be(validFrom);
    }

    [Theory]
    [InlineData(-60, 0)]
    [InlineData(-60, -1)]
    [InlineData(10, 10)]
    public async Task AddAsync_WhenAnEndedRecordOfThisParentDoesNotOverlap_ShouldNotTouchIt(
        int validFromDaysAfterJoinerDate,
        int validToDaysAfterJoinerDate
    )
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var validTo = FirstJoinerDate.AddDays(validToDaysAfterJoinerDate);
        var endedRecord = EndedLink(
            subsidiaries[0].OrganisationId,
            ParentId,
            FirstJoinerDate.AddDays(validFromDaysAfterJoinerDate),
            validTo
        );
        Subject.SubsidiaryLinkLookups.Enqueue([endedRecord]);

        var result = await AddAsync(subsidiaries);

        var added = result.Should().BeOfType<SubsidiariesAdded>().Which.Subsidiaries.Should().ContainSingle().Subject;
        added.Status.Should().Be(SubsidiaryStatus.Created);
        Changes(Context.Saves.Should().ContainSingle().Subject).Should().Equal((added.Link, EntityState.Added));
        endedRecord.ValidTo.Should().Be(validTo);
        Subject.TransactionCalls.Should().Be(0);
    }

    [Fact]
    public async Task AddAsync_WhenACreatedItemEndsARecord_ShouldSaveEndedThenNewInOneTransaction()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var endedRecord = EndedLink(
            subsidiaries[0].OrganisationId,
            ParentId,
            FirstJoinerDate.AddDays(-60),
            FirstJoinerDate.AddDays(30)
        );
        Subject.SubsidiaryLinkLookups.Enqueue([endedRecord]);

        var result = await AddAsync(subsidiaries);

        var added = result.Should().BeOfType<SubsidiariesAdded>().Which.Subsidiaries.Should().ContainSingle().Subject;
        added.Status.Should().Be(SubsidiaryStatus.Created);
        Context.Saves.Should().HaveCount(2);
        Context.Saves[0].Should().Equal((endedRecord, EntityState.Modified));
        Changes(Context.Saves[1]).Should().Equal((added.Link, EntityState.Added));
        Subject.TransactionCalls.Should().Be(1);
        Subject.SavesInTransaction.Should().Be(2);
    }

    [Theory]
    [InlineData(-60)]
    [InlineData(0)]
    [InlineData(10)]
    public async Task AddAsync_WhenLinkedToAnotherParent_ShouldEndThatLinkAndGiveCreated(
        int validFromDaysAfterJoinerDate
    )
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var otherParentLink = StoredLink(subsidiaries[0], Guid.CreateVersion7());
        var validFrom = FirstJoinerDate.AddDays(validFromDaysAfterJoinerDate);
        otherParentLink.ValidFrom = validFrom;
        otherParentLink.ExternalSubsidiaryId = ExternalSubsidiaryId;
        Subject.SubsidiaryLinkLookups.Enqueue([otherParentLink]);

        var result = await AddAsync(subsidiaries);

        var added = result.Should().BeOfType<SubsidiariesAdded>().Which.Subsidiaries.Should().ContainSingle().Subject;
        added.Status.Should().Be(SubsidiaryStatus.Created);
        ShouldBeNewLink(added.Link, subsidiaries[0]);
        otherParentLink.ValidTo.Should().Be(validFrom > FirstJoinerDate ? validFrom : FirstJoinerDate);
        otherParentLink.ValidFrom.Should().Be(validFrom);
        Context.Saves.Should().HaveCount(2);
        Context.Saves[0].Should().Equal((otherParentLink, EntityState.Modified));
        Changes(Context.Saves[1]).Should().Equal((added.Link, EntityState.Added));
        Subject.TransactionCalls.Should().Be(1);
        Subject.SavesInTransaction.Should().Be(2);
    }

    [Theory]
    [InlineData(-60, 1, true)]
    [InlineData(-60, 0, false)]
    [InlineData(-60, -1, false)]
    [InlineData(10, 10, false)]
    public async Task AddAsync_WhenAnEndedLinkToAnotherParentExists_ShouldEndItOnlyWhenItOverlaps(
        int validFromDaysAfterJoinerDate,
        int validToDaysAfterJoinerDate,
        bool overlaps
    )
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var validTo = FirstJoinerDate.AddDays(validToDaysAfterJoinerDate);
        var endedLink = EndedLink(
            subsidiaries[0].OrganisationId,
            Guid.CreateVersion7(),
            FirstJoinerDate.AddDays(validFromDaysAfterJoinerDate),
            validTo
        );
        Subject.SubsidiaryLinkLookups.Enqueue([endedLink]);

        var result = await AddAsync(subsidiaries);

        var added = result.Should().BeOfType<SubsidiariesAdded>().Which.Subsidiaries.Should().ContainSingle().Subject;
        added.Status.Should().Be(SubsidiaryStatus.Created);
        endedLink.ValidTo.Should().Be(overlaps ? FirstJoinerDate : validTo);
        if (overlaps)
            Context.Saves[0].Should().Equal((endedLink, EntityState.Modified));
        else
            Changes(Context.Saves.Should().ContainSingle().Subject).Should().Equal((added.Link, EntityState.Added));
    }

    [Fact]
    public async Task AddAsync_WhenLinksToThisParentAndTwoOtherParentsOverlap_ShouldEndThemAll()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var childId = subsidiaries[0].OrganisationId;
        List<Subsidiary> storedLinks =
        [
            EndedLink(childId, ParentId, FirstJoinerDate.AddDays(-90), FirstJoinerDate.AddDays(10)),
            EndedLink(childId, Guid.CreateVersion7(), FirstJoinerDate.AddDays(-30), FirstJoinerDate.AddDays(20)),
            StoredLink(new(childId, FirstJoinerDate.AddDays(-10)), Guid.CreateVersion7()),
        ];
        Subject.SubsidiaryLinkLookups.Enqueue(storedLinks);

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiariesAdded>()
            .Which.Subsidiaries.Should()
            .ContainSingle()
            .Which.Status.Should()
            .Be(SubsidiaryStatus.Created);
        Context.Saves[0].Should().OnlyContain(entry => entry.State == EntityState.Modified);
        Context.Saves[0].Select(entry => entry.Link).Should().Equal(storedLinks, ReferenceEquals);
        storedLinks.Should().OnlyContain(link => link.ValidTo == FirstJoinerDate);
        Logger.Entries.Should().HaveCount(2);
        Logger.Entries[0].Message.Should().Contain("Ended 2 links to other parents");
        Logger.Entries[1].Message.Should().Contain("Linked 1 ");
    }

    [Fact]
    public async Task AddAsync_WhenAnUpdatedItemOverlapsAnEndedLinkToAnotherParent_ShouldEndBothAndKeepTheExternalId()
    {
        var subsidiaries = StoredSubsidiaries(SecondJoinerDate);
        var childId = subsidiaries[0].OrganisationId;
        var currentLink = StoredLink(new(childId, FirstJoinerDate), ParentId);
        currentLink.ExternalSubsidiaryId = ExternalSubsidiaryId;
        var otherParentLink = EndedLink(
            childId,
            Guid.CreateVersion7(),
            SecondJoinerDate.AddDays(-60),
            SecondJoinerDate.AddDays(30)
        );
        Subject.SubsidiaryLinkLookups.Enqueue([currentLink, otherParentLink]);

        var result = await AddAsync(subsidiaries);

        var updated = result.Should().BeOfType<SubsidiariesAdded>().Which.Subsidiaries.Should().ContainSingle().Subject;
        updated.Status.Should().Be(SubsidiaryStatus.Updated);
        updated.Link.ExternalSubsidiaryId.Should().Be(ExternalSubsidiaryId);
        Context.Saves[0].Should().OnlyContain(entry => entry.State == EntityState.Modified);
        Context.Saves[0].Select(entry => entry.Link).Should().Equal([currentLink, otherParentLink], ReferenceEquals);
        otherParentLink.ValidTo.Should().Be(SecondJoinerDate);
        currentLink.ValidTo.Should().Be(FirstJoinerDate);
    }

    [Fact]
    public async Task AddAsync_WhenUnchanged_ShouldNotEndALinkToAnotherParent()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var childId = subsidiaries[0].OrganisationId;
        var validTo = FirstJoinerDate.AddDays(30);
        var otherParentLink = EndedLink(childId, Guid.CreateVersion7(), FirstJoinerDate.AddDays(-60), validTo);
        Subject.SubsidiaryLinkLookups.Enqueue([StoredLink(subsidiaries[0], ParentId), otherParentLink]);

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiariesAdded>()
            .Which.Subsidiaries.Should()
            .ContainSingle()
            .Which.Status.Should()
            .Be(SubsidiaryStatus.Unchanged);
        Context.Saves.Should().BeEmpty();
        otherParentLink.ValidTo.Should().Be(validTo);
    }

    [Fact]
    public async Task AddAsync_WhenLinksToOtherParentsAreEnded_ShouldLogOneEntryWithTheirCountAndNoOtherIds()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, FirstJoinerDate, FirstJoinerDate);
        var firstOtherParentLink = StoredLink(subsidiaries[0], Guid.CreateVersion7());
        var secondOtherParentLink = StoredLink(subsidiaries[1], Guid.CreateVersion7());
        var redatedLink = StoredLink(new(subsidiaries[2].OrganisationId, SecondJoinerDate), ParentId);
        Subject.SubsidiaryLinkLookups.Enqueue([firstOtherParentLink, secondOtherParentLink, redatedLink]);

        await AddAsync(subsidiaries);

        Logger.Entries.Should().HaveCount(2);
        var entry = Logger.Entries[0];
        entry.Level.Should().Be(LogLevel.Information);
        entry
            .Message.Should()
            .Contain("Ended 2 links to other parents")
            .And.Contain(ParentId.ToString())
            .And.Contain($"'{Service}'");
        entry
            .Message.Should()
            .NotContain(subsidiaries[0].OrganisationId.ToString())
            .And.NotContain(subsidiaries[1].OrganisationId.ToString())
            .And.NotContain(subsidiaries[2].OrganisationId.ToString())
            .And.NotContain(firstOtherParentLink.ParentOrganisationId.ToString())
            .And.NotContain(secondOtherParentLink.ParentOrganisationId.ToString());
        Logger.Entries[1].Message.Should().Contain("Linked 3 ");
    }

    [Fact]
    public async Task AddAsync_WhenOnlyLinksToThisParentAreEnded_ShouldNotLogEndedLinks()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var redatedLink = StoredLink(new(subsidiaries[0].OrganisationId, SecondJoinerDate), ParentId);
        Subject.SubsidiaryLinkLookups.Enqueue([redatedLink]);

        await AddAsync(subsidiaries);

        redatedLink.ValidTo.Should().Be(FirstJoinerDate);
        Logger.Entries.Should().ContainSingle().Which.Message.Should().Contain("Linked 1 ");
    }

    [Fact]
    public async Task AddAsync_WhenConflictsAreSentWithNewUnchangedAndUpdatedItems_ShouldGiveEveryConflictAndSaveNothing()
    {
        var otherParentId = Guid.CreateVersion7();
        var subsidiaries = StoredSubsidiaries(
            FirstJoinerDate,
            SecondJoinerDate,
            FirstJoinerDate,
            SecondJoinerDate,
            FirstJoinerDate
        );
        var unchangedLink = StoredLink(subsidiaries[1], ParentId);
        var redatedLink = StoredLink(new(subsidiaries[2].OrganisationId, SecondJoinerDate), ParentId);
        var otherParentLink = StoredLink(subsidiaries[4], otherParentId);
        Subject.SubsidiaryLinkLookups.Enqueue([unchangedLink, redatedLink, otherParentLink]);
        Subject.SubsidiaryAsParentLookups.Enqueue([
            StoredLink(new(Guid.CreateVersion7(), SecondJoinerDate), subsidiaries[3].OrganisationId),
        ]);

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiaryConflicts>()
            .Which.Conflicts.Should()
            .Equal(
                new SubsidiaryConflict(
                    subsidiaries[3].OrganisationId,
                    SubsidiaryConflictReason.SubsidiaryIsParent,
                    null
                )
            );
        Context.Saves.Should().BeEmpty();
        Context.ChangeTracker.Entries().Should().BeEmpty();
        Subject.TransactionCalls.Should().Be(0);
        redatedLink.ValidTo.Should().BeNull();
        unchangedLink.ValidTo.Should().BeNull();
        otherParentLink.ValidTo.Should().BeNull();
    }

    [Fact]
    public async Task AddAsync_WhenAnItemLinkedToAnotherParentIsAParent_ShouldRefuseItAndEndNothing()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var itemId = subsidiaries[0].OrganisationId;
        var otherParentLink = StoredLink(new(itemId, FirstJoinerDate.AddDays(-60)), Guid.CreateVersion7());
        Subject.SubsidiaryLinkLookups.Enqueue([otherParentLink]);
        Subject.SubsidiaryAsParentLookups.Enqueue([
            StoredLink(new(Guid.CreateVersion7(), FirstJoinerDate.AddDays(-30)), itemId),
        ]);

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiaryConflicts>()
            .Which.Conflicts.Should()
            .Equal(new SubsidiaryConflict(itemId, SubsidiaryConflictReason.SubsidiaryIsParent, null));
        Context.Saves.Should().BeEmpty();
        otherParentLink.ValidTo.Should().BeNull();
    }

    [Fact]
    public async Task AddAsync_WhenRefused_ShouldLogOneEntryWithTheConflictCountAndNoOtherIds()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, SecondJoinerDate);
        var childOfTheItem = StoredLink(new(Guid.CreateVersion7(), FirstJoinerDate), subsidiaries[1].OrganisationId);
        Subject.SubsidiaryAsParentLookups.Enqueue([childOfTheItem]);

        await AddAsync(subsidiaries);

        var entry = Logger.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Information);
        entry.Message.Should().Contain("Refused 1 ").And.Contain(ParentId.ToString()).And.Contain($"'{Service}'");
        entry
            .Message.Should()
            .NotContain(subsidiaries[0].OrganisationId.ToString())
            .And.NotContain(subsidiaries[1].OrganisationId.ToString())
            .And.NotContain(childOfTheItem.ChildOrganisationId.ToString());
    }

    [Theory]
    [InlineData(-60, null, true)]
    [InlineData(-60, 1, true)]
    [InlineData(-60, 0, false)]
    [InlineData(-60, -1, false)]
    [InlineData(10, 10, false)]
    public async Task AddAsync_ForASubsidiaryThatIsAParent_ShouldRefuseOnlyWhenTheLinkOverlaps(
        int validFromDaysAfterJoinerDate,
        int? validToDaysAfterJoinerDate,
        bool refused
    )
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var itemId = subsidiaries[0].OrganisationId;
        var validFrom = FirstJoinerDate.AddDays(validFromDaysAfterJoinerDate);
        Subject.SubsidiaryAsParentLookups.Enqueue([
            validToDaysAfterJoinerDate is { } validToDays
                ? EndedLink(Guid.CreateVersion7(), itemId, validFrom, FirstJoinerDate.AddDays(validToDays))
                : StoredLink(new(Guid.CreateVersion7(), validFrom), itemId),
        ]);

        var result = await AddAsync(subsidiaries);

        if (refused)
            result
                .Should()
                .BeOfType<SubsidiaryConflicts>()
                .Which.Conflicts.Should()
                .Equal(new SubsidiaryConflict(itemId, SubsidiaryConflictReason.SubsidiaryIsParent, null));
        else
            result
                .Should()
                .BeOfType<SubsidiariesAdded>()
                .Which.Subsidiaries.Should()
                .ContainSingle()
                .Which.Status.Should()
                .Be(SubsidiaryStatus.Created);
    }

    [Fact]
    public async Task AddAsync_ForASubsidiaryThatIsAParent_ShouldRefuseAnUpdatedItemByItsNewDate()
    {
        var subsidiaries = StoredSubsidiaries(SecondJoinerDate);
        var itemId = subsidiaries[0].OrganisationId;
        var currentLink = StoredLink(subsidiaries[0] with { JoinerDate = FirstJoinerDate }, ParentId);
        Subject.SubsidiaryLinkLookups.Enqueue([currentLink]);
        Subject.SubsidiaryAsParentLookups.Enqueue([
            EndedLink(Guid.CreateVersion7(), itemId, SecondJoinerDate.AddDays(-60), SecondJoinerDate.AddDays(30)),
        ]);

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiaryConflicts>()
            .Which.Conflicts.Should()
            .Equal(new SubsidiaryConflict(itemId, SubsidiaryConflictReason.SubsidiaryIsParent, null));
        Context.Saves.Should().BeEmpty();
        Subject.TransactionCalls.Should().Be(0);
        currentLink.ValidTo.Should().BeNull();
    }

    [Fact]
    public async Task AddAsync_ForASubsidiaryThatIsAParent_ShouldNotReadOrCheckWhenEveryItemIsUnchanged()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, SecondJoinerDate);
        Subject.SubsidiaryLinkLookups.Enqueue([
            StoredLink(subsidiaries[0], ParentId),
            StoredLink(subsidiaries[1], ParentId),
        ]);
        Subject.SubsidiaryAsParentLookups.Enqueue([
            StoredLink(new(Guid.CreateVersion7(), FirstJoinerDate), subsidiaries[0].OrganisationId),
        ]);

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiariesAdded>()
            .Which.Subsidiaries.Select(subsidiary => subsidiary.Status)
            .Should()
            .Equal(SubsidiaryStatus.Unchanged, SubsidiaryStatus.Unchanged);
        Subject.SubsidiaryAsParentLookups.Should().ContainSingle();
    }

    [Fact]
    public async Task AddAsync_ForAParentThatIsASubsidiary_ShouldRefuseEveryNewItemWithTheParentOfTheParentAndSaveNothing()
    {
        var parentOfTheParentId = Guid.CreateVersion7();
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, SecondJoinerDate);
        Subject.ParentAsChildLookups.Enqueue([
            StoredLink(new(ParentId, SecondJoinerDate.AddDays(-60)), parentOfTheParentId),
        ]);

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiaryConflicts>()
            .Which.Conflicts.Should()
            .Equal(
                new SubsidiaryConflict(
                    subsidiaries[0].OrganisationId,
                    SubsidiaryConflictReason.ParentIsSubsidiary,
                    parentOfTheParentId
                ),
                new SubsidiaryConflict(
                    subsidiaries[1].OrganisationId,
                    SubsidiaryConflictReason.ParentIsSubsidiary,
                    parentOfTheParentId
                )
            );
        Context.Saves.Should().BeEmpty();
        Context.ChangeTracker.Entries().Should().BeEmpty();
        Logger.Entries.Should().ContainSingle().Which.Message.Should().Contain("Refused 2 ");
    }

    [Theory]
    [InlineData(-60, null, true)]
    [InlineData(-60, 1, true)]
    [InlineData(-60, 0, false)]
    [InlineData(-60, -1, false)]
    [InlineData(10, 10, false)]
    public async Task AddAsync_ForAParentThatIsASubsidiary_ShouldRefuseOnlyWhenTheLinkOverlaps(
        int validFromDaysAfterJoinerDate,
        int? validToDaysAfterJoinerDate,
        bool refused
    )
    {
        var parentOfTheParentId = Guid.CreateVersion7();
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var itemId = subsidiaries[0].OrganisationId;
        var validFrom = FirstJoinerDate.AddDays(validFromDaysAfterJoinerDate);
        Subject.ParentAsChildLookups.Enqueue([
            validToDaysAfterJoinerDate is { } validToDays
                ? EndedLink(ParentId, parentOfTheParentId, validFrom, FirstJoinerDate.AddDays(validToDays))
                : StoredLink(new(ParentId, validFrom), parentOfTheParentId),
        ]);

        var result = await AddAsync(subsidiaries);

        if (refused)
            result
                .Should()
                .BeOfType<SubsidiaryConflicts>()
                .Which.Conflicts.Should()
                .Equal(
                    new SubsidiaryConflict(itemId, SubsidiaryConflictReason.ParentIsSubsidiary, parentOfTheParentId)
                );
        else
            result
                .Should()
                .BeOfType<SubsidiariesAdded>()
                .Which.Subsidiaries.Should()
                .ContainSingle()
                .Which.Status.Should()
                .Be(SubsidiaryStatus.Created);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddAsync_ForAParentThatIsASubsidiary_ShouldReportTheCurrentParentElseTheLatestEndedOne(
        bool theParentHasACurrentLink
    )
    {
        var currentParentId = Guid.CreateVersion7();
        var latestEndedParentId = Guid.CreateVersion7();
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        List<Subsidiary> parentAsChildLinks =
        [
            EndedLink(ParentId, Guid.CreateVersion7(), FirstJoinerDate.AddDays(-100), FirstJoinerDate.AddDays(30)),
            EndedLink(ParentId, latestEndedParentId, FirstJoinerDate.AddDays(-50), FirstJoinerDate.AddDays(20)),
            EndedLink(ParentId, Guid.CreateVersion7(), FirstJoinerDate.AddDays(-80), FirstJoinerDate.AddDays(40)),
        ];
        if (theParentHasACurrentLink)
            parentAsChildLinks.Insert(1, StoredLink(new(ParentId, FirstJoinerDate.AddDays(-200)), currentParentId));
        Subject.ParentAsChildLookups.Enqueue(parentAsChildLinks);

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiaryConflicts>()
            .Which.Conflicts.Should()
            .ContainSingle()
            .Which.ParentOrganisationId.Should()
            .Be(theParentHasACurrentLink ? currentParentId : latestEndedParentId);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task AddAsync_ForAParentThatIsASubsidiary_ShouldRefuseTheTopOfACircle(int organisationsInTheCircle)
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var topId = subsidiaries[0].OrganisationId;
        var parentOfTheParentId = organisationsInTheCircle == 2 ? topId : Guid.CreateVersion7();
        var subsidiaryOfTheTopId = organisationsInTheCircle == 2 ? ParentId : parentOfTheParentId;
        var linkedFrom = FirstJoinerDate.AddDays(-60);
        Subject.ParentAsChildLookups.Enqueue([StoredLink(new(ParentId, linkedFrom), parentOfTheParentId)]);
        Subject.SubsidiaryAsParentLookups.Enqueue([StoredLink(new(subsidiaryOfTheTopId, linkedFrom), topId)]);

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiaryConflicts>()
            .Which.Conflicts.Should()
            .Equal(new SubsidiaryConflict(topId, SubsidiaryConflictReason.ParentIsSubsidiary, parentOfTheParentId));
        Context.Saves.Should().BeEmpty();
    }

    [Fact]
    public async Task AddAsync_ForAParentThatIsASubsidiary_ShouldRefuseAnUpdatedItemByItsNewDate()
    {
        var parentOfTheParentId = Guid.CreateVersion7();
        var subsidiaries = StoredSubsidiaries(SecondJoinerDate);
        var itemId = subsidiaries[0].OrganisationId;
        var currentLink = StoredLink(subsidiaries[0] with { JoinerDate = FirstJoinerDate }, ParentId);
        Subject.SubsidiaryLinkLookups.Enqueue([currentLink]);
        Subject.ParentAsChildLookups.Enqueue([
            EndedLink(ParentId, parentOfTheParentId, SecondJoinerDate.AddDays(-60), SecondJoinerDate.AddDays(30)),
        ]);

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiaryConflicts>()
            .Which.Conflicts.Should()
            .Equal(new SubsidiaryConflict(itemId, SubsidiaryConflictReason.ParentIsSubsidiary, parentOfTheParentId));
        Context.Saves.Should().BeEmpty();
        Subject.TransactionCalls.Should().Be(0);
        currentLink.ValidTo.Should().BeNull();
    }

    [Fact]
    public async Task AddAsync_ForAParentThatIsASubsidiary_ShouldNotReadOrCheckWhenEveryItemIsUnchanged()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, SecondJoinerDate);
        Subject.SubsidiaryLinkLookups.Enqueue([
            StoredLink(subsidiaries[0], ParentId),
            StoredLink(subsidiaries[1], ParentId),
        ]);
        Subject.ParentAsChildLookups.Enqueue([
            StoredLink(new(ParentId, SecondJoinerDate.AddDays(-60)), Guid.CreateVersion7()),
        ]);

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiariesAdded>()
            .Which.Subsidiaries.Select(subsidiary => subsidiary.Status)
            .Should()
            .Equal(SubsidiaryStatus.Unchanged, SubsidiaryStatus.Unchanged);
        Subject.ParentAsChildLookups.Should().ContainSingle();
    }

    [Fact]
    public async Task AddAsync_WhenAnUnchangedItemPrecedesANewItem_ShouldCheckOnlyTheNewItem()
    {
        var parentOfTheParentId = Guid.CreateVersion7();
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, SecondJoinerDate);
        var unchangedItemId = subsidiaries[0].OrganisationId;
        Subject.SubsidiaryLinkLookups.Enqueue([StoredLink(subsidiaries[0], ParentId)]);
        Subject.ParentAsChildLookups.Enqueue([
            StoredLink(new(ParentId, SecondJoinerDate.AddDays(-60)), parentOfTheParentId),
        ]);
        Subject.SubsidiaryAsParentLookups.Enqueue([
            StoredLink(new(Guid.CreateVersion7(), FirstJoinerDate), unchangedItemId),
        ]);

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiaryConflicts>()
            .Which.Conflicts.Should()
            .Equal(
                new SubsidiaryConflict(
                    subsidiaries[1].OrganisationId,
                    SubsidiaryConflictReason.ParentIsSubsidiary,
                    parentOfTheParentId
                )
            );
        Context.Saves.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddAsync_WhenAnItemBreaksSeveralRules_ShouldGiveTheFirstReasonOnly(bool theItemHasAnotherParent)
    {
        var otherParentId = Guid.CreateVersion7();
        var parentOfTheParentId = Guid.CreateVersion7();
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var itemId = subsidiaries[0].OrganisationId;
        var linkedFrom = FirstJoinerDate.AddDays(-60);
        if (theItemHasAnotherParent)
            Subject.SubsidiaryLinkLookups.Enqueue([StoredLink(new(itemId, linkedFrom), otherParentId)]);
        Subject.ParentAsChildLookups.Enqueue([StoredLink(new(ParentId, linkedFrom), parentOfTheParentId)]);
        Subject.SubsidiaryAsParentLookups.Enqueue([StoredLink(new(Guid.CreateVersion7(), linkedFrom), itemId)]);

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiaryConflicts>()
            .Which.Conflicts.Should()
            .Equal(new SubsidiaryConflict(itemId, SubsidiaryConflictReason.ParentIsSubsidiary, parentOfTheParentId));
        Context.Saves.Should().BeEmpty();
    }

    [Fact]
    public async Task AddAsync_WhenTheSaveBreaksTheCurrentLinkIndex_ShouldGiveUnchangedAndSaveOnlyTheNewLink()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate, SecondJoinerDate);
        var raced = StoredLink(subsidiaries[0], ParentId);
        Subject.SubsidiaryLinkLookups.Enqueue([]);
        Subject.SubsidiaryLinkLookups.Enqueue([raced]);
        Context.Failures.Enqueue(UniqueViolation("ux_subsidiary_current"));

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiariesAdded>()
            .Which.Subsidiaries.Should()
            .SatisfyRespectively(
                first =>
                {
                    first.Status.Should().Be(SubsidiaryStatus.Unchanged);
                    first.Link.Should().BeSameAs(raced);
                },
                second => second.Status.Should().Be(SubsidiaryStatus.Created)
            );
        var save = Context.Saves.Should().ContainSingle().Subject;
        save.Should().ContainSingle().Which.State.Should().Be(EntityState.Added);
        ShouldBeNewLink(save.Single().Link, subsidiaries[1]);
        Subject.SubsidiaryLinkLookupCount.Should().Be(2);
        Subject.OrganisationLookupCount.Should().Be(2);
        Logger.Entries.Should().ContainSingle().Which.Message.Should().Contain("Linked 2 ");
    }

    [Fact]
    public async Task AddAsync_WhenTheSaveBreaksTheCurrentLinkIndex_ShouldForgetTheFailedAttempt()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        Subject.SubsidiaryLinkLookups.Enqueue([]);
        Subject.SubsidiaryLinkLookups.Enqueue([StoredLink(subsidiaries[0], ParentId)]);
        Context.Failures.Enqueue(UniqueViolation("ux_subsidiary_current"));

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiariesAdded>()
            .Which.Subsidiaries.Should()
            .ContainSingle()
            .Which.Status.Should()
            .Be(SubsidiaryStatus.Unchanged);
        Context.Saves.Should().BeEmpty();
        Context.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task AddAsync_WhenTheSaveBreaksTheCurrentLinkIndex_ShouldGiveUpdatedFromTheSecondLookUp()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var raced = StoredLink(subsidiaries[0] with { JoinerDate = SecondJoinerDate }, ParentId);
        raced.ExternalSubsidiaryId = ExternalSubsidiaryId;
        Subject.SubsidiaryLinkLookups.Enqueue([]);
        Subject.SubsidiaryLinkLookups.Enqueue([raced]);
        Context.Failures.Enqueue(UniqueViolation("ux_subsidiary_current"));

        var result = await AddAsync(subsidiaries);

        var updated = result.Should().BeOfType<SubsidiariesAdded>().Which.Subsidiaries.Should().ContainSingle().Subject;
        updated.Status.Should().Be(SubsidiaryStatus.Updated);
        updated.Link.ExternalSubsidiaryId.Should().Be(ExternalSubsidiaryId);
        Subject.TransactionCalls.Should().Be(1);
        Context.Saves.Should().HaveCount(2);
        Changes(Context.Saves[0]).Should().ContainSingle().Which.Should().Be((raced, EntityState.Modified));
        raced.ValidTo.Should().Be(FirstJoinerDate);
        Changes(Context.Saves[1]).Should().ContainSingle().Which.Should().Be((updated.Link, EntityState.Added));
    }

    [Fact]
    public async Task AddAsync_WhenTheSaveBreaksTheCurrentLinkIndex_ShouldEndTheOtherParentLinkOfTheSecondLookUpAndGiveCreated()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var otherParentId = Guid.CreateVersion7();
        var raced = StoredLink(subsidiaries[0], otherParentId);
        Subject.SubsidiaryLinkLookups.Enqueue([]);
        Subject.SubsidiaryLinkLookups.Enqueue([raced]);
        Context.Failures.Enqueue(UniqueViolation("ux_subsidiary_current"));

        var result = await AddAsync(subsidiaries);

        var created = result.Should().BeOfType<SubsidiariesAdded>().Which.Subsidiaries.Should().ContainSingle().Subject;
        created.Status.Should().Be(SubsidiaryStatus.Created);
        ShouldBeNewLink(created.Link, subsidiaries[0]);
        Subject.TransactionCalls.Should().Be(1);
        Context.Saves.Should().HaveCount(2);
        Changes(Context.Saves[0]).Should().ContainSingle().Which.Should().Be((raced, EntityState.Modified));
        raced.ValidTo.Should().Be(FirstJoinerDate);
        Changes(Context.Saves[1]).Should().ContainSingle().Which.Should().Be((created.Link, EntityState.Added));
    }

    [Fact]
    public async Task AddAsync_WhenTheSaveBreaksTheCurrentLinkIndex_ShouldApplyTheRulesToTheSecondLookUp()
    {
        var parentOfTheParentId = Guid.CreateVersion7();
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        Subject.ParentAsChildLookups.Enqueue([]);
        Subject.ParentAsChildLookups.Enqueue([
            StoredLink(new(ParentId, FirstJoinerDate.AddDays(-60)), parentOfTheParentId),
        ]);
        Context.Failures.Enqueue(UniqueViolation("ux_subsidiary_current"));

        var result = await AddAsync(subsidiaries);

        result
            .Should()
            .BeOfType<SubsidiaryConflicts>()
            .Which.Conflicts.Should()
            .Equal(
                new SubsidiaryConflict(
                    subsidiaries[0].OrganisationId,
                    SubsidiaryConflictReason.ParentIsSubsidiary,
                    parentOfTheParentId
                )
            );
        Subject.SubsidiaryLinkLookupCount.Should().Be(2);
        Context.Saves.Should().BeEmpty();
        Context.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task AddAsync_WhenTheSaveBreaksTheCurrentLinkIndexTwice_ShouldThrowTheSecondFailure()
    {
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        var second = UniqueViolation("ux_subsidiary_current");
        Context.Failures.Enqueue(UniqueViolation("ux_subsidiary_current"));
        Context.Failures.Enqueue(second);

        var act = () => AddAsync(subsidiaries);

        (await act.Should().ThrowAsync<DbUpdateException>()).Which.Should().BeSameAs(second);
        Subject.SubsidiaryLinkLookupCount.Should().Be(2);
        Logger.Entries.Should().BeEmpty();
    }

    private static readonly Dictionary<string, Func<DbUpdateException>> FailuresByName = new()
    {
        ["another unique index"] = () => UniqueViolation("subsidiary_pkey"),
        ["another error on ux_subsidiary_current"] = () =>
            Failure(PostgresErrorCodes.CheckViolation, "ux_subsidiary_current"),
        ["a foreign key"] = () => Failure(PostgresErrorCodes.ForeignKeyViolation, "fk_subsidiary_child_organisation"),
        ["not from Postgres"] = () => new DbUpdateException("Failed"),
    };

    public static TheoryData<string> OtherFailures => [.. FailuresByName.Keys];

    [Theory]
    [MemberData(nameof(OtherFailures))]
    public async Task AddAsync_WhenAnythingElseFails_ShouldThrowAfterOneLookUp(string failureName)
    {
        var failure = FailuresByName[failureName]();
        var subsidiaries = StoredSubsidiaries(FirstJoinerDate);
        Context.Failures.Enqueue(failure);

        var act = () => AddAsync(subsidiaries);

        (await act.Should().ThrowAsync<DbUpdateException>()).Which.Should().BeSameAs(failure);
        Subject.SubsidiaryLinkLookupCount.Should().Be(1);
    }

    [Fact]
    public void LinksThatCoverADate_ShouldReadRowsOfTheServiceThatCoverADate()
    {
        var sql = Subject.LinksThatCoverADateSql(Service);

        sql.Should().Contain("valid_to IS NULL");
        sql.Should().MatchRegex(@"\.valid_from < \w+\.valid_to");
        sql.Should().MatchRegex(@"\.service = @\w+");
    }

    [Fact]
    public async Task GetAsync_WhenTheParentIsMissing_ShouldGiveNullAndReadNoSubsidiaries()
    {
        Subject.ParentExists = false;
        Subject.SubsidiaryOrganisations.Add(StoredOrganisation());

        var result = await GetAsync();

        result.Should().BeNull();
        Subject.SubsidiaryLookups.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAsync_WhenTheParentIsStored_ShouldGiveTheSubsidiariesOfTheParentAndService()
    {
        Subject.SubsidiaryOrganisations.AddRange([StoredOrganisation(), StoredOrganisation()]);

        var result = await GetAsync();

        result.Should().Equal(Subject.SubsidiaryOrganisations);
        Subject.SubsidiaryLookups.Should().Equal((ParentId, Service));
    }

    [Fact]
    public async Task GetAsync_WhenTheParentIsStored_ShouldReadTheSubsidiariesForTheClockDate()
    {
        await GetAsync();

        Subject.SubsidiaryLookupDates.Should().Equal(LondonDate);
    }

    [Fact]
    public async Task GetAsync_WithNoSubsidiaries_ShouldGiveAnEmptyList()
    {
        var result = await GetAsync();

        result.Should().NotBeNull().And.BeEmpty();
        Subject.SubsidiaryLookups.Should().ContainSingle();
    }

    [Fact]
    public void SubsidiariesOf_ShouldReadTheParentAndServiceInIdOrder()
    {
        var sql = Subject.SubsidiariesOfSql(ParentId, Service, LondonDate);

        sql.Should().MatchRegex(@"\.parent_organisation_id = @\w+");
        sql.Should().MatchRegex(@"\.service = @\w+");
        sql.Should().MatchRegex(@"ORDER BY \w+\.id");
        // The collection include orders the SQL by id on its own, so only the query proves the order.
        // This checks the query's shape, not its result: a harmless rewrite of the query, such as
        // moving the OrderBy or renaming its lambda parameter, fails it, and is expected to update it
        Subject
            .SubsidiariesOfExpression(ParentId, Service, LondonDate)
            .Should()
            .MatchRegex(@"\.OrderBy\((\w+) => \1\.Id\)");
    }

    [Theory]
    [InlineData(-60, null, true)]
    [InlineData(0, null, true)]
    [InlineData(1, null, false)]
    [InlineData(-60, 1, true)]
    [InlineData(0, 1, true)]
    [InlineData(-60, 0, false)]
    [InlineData(-60, -1, false)]
    [InlineData(-10, -10, false)]
    [InlineData(0, 0, false)]
    [InlineData(10, 10, false)]
    public void ActiveOn_ShouldFollowTheLinkDates(
        int validFromDaysAfterLondonDate,
        int? validToDaysAfterLondonDate,
        bool active
    )
    {
        var childId = Guid.CreateVersion7();
        var validFrom = LondonDate.AddDays(validFromDaysAfterLondonDate);
        var link = validToDaysAfterLondonDate is { } validToDays
            ? EndedLink(childId, ParentId, validFrom, LondonDate.AddDays(validToDays))
            : StoredLink(new(childId, validFrom), ParentId);

        TestService.IsActiveOn(link, LondonDate).Should().Be(active);
    }

    [Fact]
    public void SubsidiariesOf_ShouldReadOnlyLinksActiveOnTheDate()
    {
        var sql = Subject.SubsidiariesOfSql(ParentId, Service, LondonDate);
        const string validFromCondition = @"\.valid_from <= (@\w+)";
        // The current-address include has its own valid_to IS NULL, so tie this one to the link's > test
        const string validToCondition = @"\((\w+)\.valid_to IS NULL OR \1\.valid_to > (@\w+)\)";
        var londonDateText = LondonDate.ToString(CultureInfo.InvariantCulture);

        sql.Should().MatchRegex(validFromCondition);
        sql.Should().MatchRegex(validToCondition);
        var validFromParameter = Regex.Match(sql, validFromCondition).Groups[1].Value;
        var validToParameter = Regex.Match(sql, validToCondition).Groups[2].Value;
        sql.Should().Contain($"-- {validFromParameter}='{londonDateText}'");
        sql.Should().Contain($"-- {validToParameter}='{londonDateText}'");
    }

    [Fact]
    public async Task FindSubsidiariesAsync_ShouldSendTheParentServiceAndDate()
    {
        var commands = new RecordingCommandInterceptor();
        await using var context = new PostgresDbContext(
            new DbContextOptionsBuilder<PostgresDbContext>()
                .UseNpgsql("Host=127.0.0.1;Database=waste_organisations")
                .AddInterceptors(new NoOpenConnectionInterceptor(), commands)
                .Options
        );
        var service = new QueryService(context);

        var subsidiaries = await service.FindAsync(ParentId, Service, LondonDate);

        subsidiaries.Should().BeEmpty();
        var parameters = commands.Commands.Should().ContainSingle().Subject;
        parameters.Should().Contain(ParentId).And.Contain(Service).And.Contain(LondonDate);
    }

    [Fact]
    public void SubsidiaryLinks_ShouldReadOnlyRowsOfTheGivenChildren()
    {
        var sql = Subject.SubsidiaryLinksSql(Service, [Guid.CreateVersion7()]);

        sql.Should().MatchRegex(@"\.child_organisation_id = ANY \(@\w+\)");
        sql.Should().NotMatchRegex(@"\.parent_organisation_id = ANY");
        sql.Should().Contain("valid_to IS NULL");
    }

    [Fact]
    public void SubsidiaryAsParentLinks_ShouldReadOnlyRowsOfTheGivenParents()
    {
        var sql = Subject.SubsidiaryAsParentLinksSql(Service, [Guid.CreateVersion7()]);

        sql.Should().MatchRegex(@"\.parent_organisation_id = ANY \(@\w+\)");
        sql.Should().NotMatchRegex(@"\.child_organisation_id = ANY");
        sql.Should().Contain("valid_to IS NULL");
    }

    [Fact]
    public void ParentAsChildLinks_ShouldReadOnlyRowsWhoseChildIsTheParent()
    {
        var sql = Subject.ParentAsChildLinksSql(Service, ParentId);

        sql.Should().MatchRegex(@"\.child_organisation_id = @\w+");
        sql.Should().NotContain("parent_organisation_id =");
        sql.Should().Contain("valid_to IS NULL");
    }

    private static void ShouldBeNewLink(Subsidiary link, SubsidiaryToAdd subsidiary)
    {
        link.Id.Version.Should().Be(7);
        link.ParentOrganisationId.Should().Be(ParentId);
        link.ChildOrganisationId.Should().Be(subsidiary.OrganisationId);
        link.Service.Should().Be(Service);
        link.ValidFrom.Should().Be(subsidiary.JoinerDate);
        link.ValidTo.Should().BeNull();
        link.ExternalSubsidiaryId.Should().BeNull();
    }

    /// <summary>The entries of one save that the save writes.</summary>
    private static IEnumerable<(Subsidiary Link, EntityState State)> Changes(
        IEnumerable<(Subsidiary Link, EntityState State)> save
    ) => save.Where(entry => entry.State != EntityState.Unchanged);

    private Task<AddSubsidiariesResult> AddAsync(IReadOnlyList<SubsidiaryToAdd> subsidiaries) =>
        Subject.AddAsync(ParentId, Service, subsidiaries, TestContext.Current.CancellationToken);

    private Task<IReadOnlyList<Organisation>?> GetAsync() =>
        Subject.GetAsync(ParentId, Service, TestContext.Current.CancellationToken);

    private static Organisation StoredOrganisation() =>
        new()
        {
            Id = Guid.CreateVersion7(),
            RegulatorNation = "GB-ENG",
            ValidFrom = new DateOnly(2026, 7, 1),
        };

    /// <summary>One request item per joiner date, each for an organisation the look-up finds.</summary>
    private List<SubsidiaryToAdd> StoredSubsidiaries(params DateOnly[] joinerDates)
    {
        var subsidiaries = joinerDates
            .Select(joinerDate => new SubsidiaryToAdd(Guid.CreateVersion7(), joinerDate))
            .ToList();
        Subject.StoredOrganisationIds.AddRange(subsidiaries.Select(subsidiary => subsidiary.OrganisationId));

        return subsidiaries;
    }

    private static Subsidiary StoredLink(SubsidiaryToAdd subsidiary, Guid parentId) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            ParentOrganisationId = parentId,
            ChildOrganisationId = subsidiary.OrganisationId,
            Service = Service,
            ValidFrom = subsidiary.JoinerDate,
        };

    private static Subsidiary EndedLink(Guid childId, Guid parentId, DateOnly validFrom, DateOnly validTo) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            ParentOrganisationId = parentId,
            ChildOrganisationId = childId,
            Service = Service,
            ValidFrom = validFrom,
            ValidTo = validTo,
        };

    private static DbUpdateException UniqueViolation(string constraintName) =>
        Failure(PostgresErrorCodes.UniqueViolation, constraintName);

    private static DbUpdateException Failure(string sqlState, string constraintName) =>
        new(
            "An error occurred while saving the entity changes.",
            new PostgresException("Failed", "ERROR", "ERROR", sqlState, constraintName: constraintName)
        );

    // Runs the real look-up: the connection is never opened and each command reads no rows, so the
    // parameters the look-up sends can be checked without a database. The SQL itself is checked
    // through ToQueryString in SubsidiariesOf_ShouldReadOnlyLinksActiveOnTheDate
    private sealed class QueryService(PostgresDbContext context)
        : SubsidiaryService(context, Substitute.For<ILogger<SubsidiaryService>>(), Substitute.For<ILondonClock>())
    {
        public Task<List<Organisation>> FindAsync(Guid parentId, string service, DateOnly date) =>
            FindSubsidiariesAsync(parentId, service, date, TestContext.Current.CancellationToken);
    }

    private sealed class NoOpenConnectionInterceptor : DbConnectionInterceptor
    {
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(InterceptionResult.Suppress());
    }

    private sealed class RecordingCommandInterceptor : DbCommandInterceptor
    {
        /// <summary>The parameter values of each command, in call order.</summary>
        public List<List<object?>> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            Commands.Add(command.Parameters.Cast<DbParameter>().Select(parameter => parameter.Value).ToList());

            return ValueTask.FromResult(
                InterceptionResult<DbDataReader>.SuppressWithResult(new DataTable().CreateDataReader())
            );
        }
    }

    private sealed class FakeContext()
        : PostgresDbContext(
            new DbContextOptionsBuilder<PostgresDbContext>()
                .UseNpgsql("Host=127.0.0.1;Database=waste_organisations")
                .Options
        )
    {
        /// <summary>The failures the next saves throw, in call order; a failed save is not recorded.</summary>
        public Queue<DbUpdateException> Failures { get; } = new();

        /// <summary>The links tracked at each save, with their state.</summary>
        public List<List<(Subsidiary Link, EntityState State)>> Saves { get; } = [];

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (Failures.TryDequeue(out var failure))
                throw failure;

            Saves.Add(ChangeTracker.Entries<Subsidiary>().Select(entry => (entry.Entity, entry.State)).ToList());
            ChangeTracker.AcceptAllChanges();

            return Task.FromResult(0);
        }
    }

    private sealed class RecordingLogger : ILogger<SubsidiaryService>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class TestService(FakeContext context, RecordingLogger logger)
        : SubsidiaryService(context, logger, LondonClockOn(LondonDate))
    {
        private readonly FakeContext _context = context;

        public bool ParentExists { get; set; } = true;

        /// <summary>The organisation ids the subsidiary look-up finds.</summary>
        public List<Guid> StoredOrganisationIds { get; } = [];

        /// <summary>The links each subsidiary link look-up gives, in call order; no link once empty.</summary>
        public Queue<List<Subsidiary>> SubsidiaryLinkLookups { get; } = new();

        /// <summary>The links each look-up of links with an item as parent gives, in call order; no link once empty.</summary>
        public Queue<List<Subsidiary>> SubsidiaryAsParentLookups { get; } = new();

        /// <summary>The links each look-up of links with the parent as child gives, in call order; no link once empty.</summary>
        public Queue<List<Subsidiary>> ParentAsChildLookups { get; } = new();

        /// <summary>The number of times each transaction runs its saves, as an execution strategy retry does.</summary>
        public int SaveRuns { get; set; } = 1;

        /// <summary>The number of calls that saved in a transaction.</summary>
        public int TransactionCalls { get; private set; }

        /// <summary>The number of saves made inside the transaction delegate.</summary>
        public int SavesInTransaction { get; private set; }

        /// <summary>The number of subsidiary link look-ups.</summary>
        public int SubsidiaryLinkLookupCount { get; private set; }

        /// <summary>The organisations the subsidiaries look-up gives.</summary>
        public List<Organisation> SubsidiaryOrganisations { get; } = [];

        /// <summary>The parent id and service of each subsidiaries look-up, in call order.</summary>
        public List<(Guid ParentId, string Service)> SubsidiaryLookups { get; } = [];

        /// <summary>The date of each subsidiaries look-up, in call order.</summary>
        public List<DateOnly> SubsidiaryLookupDates { get; } = [];

        /// <summary>The number of parent and subsidiary organisation look-ups.</summary>
        public int OrganisationLookupCount { get; private set; }

        private static ILondonClock LondonClockOn(DateOnly date)
        {
            var londonClock = Substitute.For<ILondonClock>();
            londonClock.Today.Returns(date);

            return londonClock;
        }

        public static bool IsActiveOn(Subsidiary link, DateOnly date) => ActiveOn(date).Compile()(link);

        public string LinksThatCoverADateSql(string service) => LinksThatCoverADate(service).ToQueryString();

        public string SubsidiaryLinksSql(string service, IReadOnlyCollection<Guid> childIds) =>
            SubsidiaryLinks(service, childIds).ToQueryString();

        public string SubsidiaryAsParentLinksSql(string service, IReadOnlyCollection<Guid> parentIds) =>
            SubsidiaryAsParentLinks(service, parentIds).ToQueryString();

        public string ParentAsChildLinksSql(string service, Guid organisationId) =>
            ParentAsChildLinks(service, organisationId).ToQueryString();

        public string SubsidiariesOfSql(Guid parentId, string service, DateOnly date) =>
            SubsidiariesOf(parentId, service, date).ToQueryString();

        public string SubsidiariesOfExpression(Guid parentId, string service, DateOnly date) =>
            SubsidiariesOf(parentId, service, date).Expression.ToString();

        protected override Task<bool> OrganisationExistsAsync(Guid id, CancellationToken cancellationToken)
        {
            OrganisationLookupCount++;

            return Task.FromResult(ParentExists && id == ParentId);
        }

        // Reversed, as the query gives the stored ids in no set order
        protected override Task<List<Guid>> FindOrganisationIdsAsync(
            IReadOnlyCollection<Guid> ids,
            CancellationToken cancellationToken
        )
        {
            OrganisationLookupCount++;

            return Task.FromResult(ids.Where(StoredOrganisationIds.Contains).Reverse().ToList());
        }

        protected override Task<List<Subsidiary>> FindSubsidiaryLinksAsync(
            string service,
            IReadOnlyCollection<Guid> childIds,
            CancellationToken cancellationToken
        )
        {
            SubsidiaryLinkLookupCount++;

            return Task.FromResult(SubsidiaryLinkLookups.TryDequeue(out var links) ? links : []);
        }

        protected override Task<List<Organisation>> FindSubsidiariesAsync(
            Guid parentId,
            string service,
            DateOnly date,
            CancellationToken cancellationToken
        )
        {
            SubsidiaryLookups.Add((parentId, service));
            SubsidiaryLookupDates.Add(date);

            return Task.FromResult(SubsidiaryOrganisations.ToList());
        }

        protected override Task<List<Subsidiary>> FindSubsidiaryAsParentLinksAsync(
            string service,
            IReadOnlyCollection<Guid> parentIds,
            CancellationToken cancellationToken
        ) => Task.FromResult(SubsidiaryAsParentLookups.TryDequeue(out var links) ? links : []);

        // The fake context has no database to open a transaction on
        protected override async Task SaveInTransactionAsync(
            Func<CancellationToken, Task> save,
            CancellationToken cancellationToken
        )
        {
            TransactionCalls++;
            var savesBefore = _context.Saves.Count;

            for (var run = 0; run < SaveRuns; run++)
                await save(cancellationToken);

            SavesInTransaction += _context.Saves.Count - savesBefore;
        }

        protected override Task<List<Subsidiary>> FindParentAsChildLinksAsync(
            string service,
            Guid organisationId,
            CancellationToken cancellationToken
        ) => Task.FromResult(ParentAsChildLookups.TryDequeue(out var links) ? links : []);
    }
}
