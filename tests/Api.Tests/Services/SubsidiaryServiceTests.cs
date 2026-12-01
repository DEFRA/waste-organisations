using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Defra.WasteOrganisations.Api.Tests.Services;

// The context is built on the Npgsql provider without a database, as in PostgresOrganisationServiceTests:
// adding opens no connection, the save is faked and the look-ups are stubbed. Api.IntegrationTests
// prove the queries and the rows against Postgres
public class SubsidiaryServiceTests
{
    private const string Service = "rpd";

    private static readonly Guid ParentId = Guid.CreateVersion7();
    private static readonly DateOnly FirstJoinerDate = new(2026, 9, 1);
    private static readonly DateOnly SecondJoinerDate = new(2025, 4, 30);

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
        entry.Message.Should().Contain(ParentId.ToString()).And.Contain($"'{Service}'").And.Contain("Added 2 ");
        entry
            .Message.Should()
            .NotContain(subsidiaries[0].OrganisationId.ToString())
            .And.NotContain(subsidiaries[1].OrganisationId.ToString());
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

    private Task<AddSubsidiariesResult> AddAsync(IReadOnlyList<SubsidiaryToAdd> subsidiaries) =>
        Subject.AddAsync(ParentId, Service, subsidiaries, TestContext.Current.CancellationToken);

    /// <summary>One request item per joiner date, each for an organisation the look-up finds.</summary>
    private List<SubsidiaryToAdd> StoredSubsidiaries(params DateOnly[] joinerDates)
    {
        var subsidiaries = joinerDates
            .Select(joinerDate => new SubsidiaryToAdd(Guid.CreateVersion7(), joinerDate))
            .ToList();
        Subject.StoredOrganisationIds.AddRange(subsidiaries.Select(subsidiary => subsidiary.OrganisationId));

        return subsidiaries;
    }

    private sealed class FakeContext()
        : PostgresDbContext(
            new DbContextOptionsBuilder<PostgresDbContext>()
                .UseNpgsql("Host=127.0.0.1;Database=waste_organisations")
                .Options
        )
    {
        /// <summary>The links tracked at each save, with their state.</summary>
        public List<List<(Subsidiary Link, EntityState State)>> Saves { get; } = [];

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            Saves.Add(ChangeTracker.Entries<Subsidiary>().Select(entry => (entry.Entity, entry.State)).ToList());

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

    private sealed class TestService(FakeContext context, RecordingLogger logger) : SubsidiaryService(context, logger)
    {
        public bool ParentExists { get; set; } = true;

        /// <summary>The organisation ids the subsidiary look-up finds.</summary>
        public List<Guid> StoredOrganisationIds { get; } = [];

        protected override Task<bool> OrganisationExistsAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(ParentExists && id == ParentId);

        // Reversed, as the query gives the stored ids in no set order
        protected override Task<List<Guid>> FindOrganisationIdsAsync(
            IReadOnlyCollection<Guid> ids,
            CancellationToken cancellationToken
        ) => Task.FromResult(ids.Where(StoredOrganisationIds.Contains).Reverse().ToList());
    }
}
