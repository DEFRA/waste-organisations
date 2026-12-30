using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Extensions;
using Defra.WasteOrganisations.Api.Mapping;
using Defra.WasteOrganisations.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Address = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Address;
using Organisation = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Organisation;

namespace Defra.WasteOrganisations.Api.Tests.Services;

// The context is built on the Npgsql provider without a database, as in PostgresDbContextModelTests:
// attaching and adding open no connection, the save is faked and the look-ups are stubbed. What
// matters here is what is tracked at each save, which decides what EF Core would insert: a stored
// address must be Unchanged, never re-inserted, and only a ux_address_values race is retried.
// Api.IntegrationTests prove the queries against Postgres, and the race with a look-up made to
// miss a stored address (Services/PostgresOrganisationServiceTests)
public class PostgresOrganisationServiceTests
{
    private static readonly Guid OrganisationTypeId = Guid.NewGuid();
    private static readonly DateOnly GivenValidFrom = new(2026, 7, 1);

    private static readonly IReadOnlyList<(Guid Id, string Name)> UsageTypes = Enum.GetValues<AddressType>()
        .Select(kind => (Guid.NewGuid(), kind.ToJsonValue()))
        .ToList();

    private static readonly IReadOnlyDictionary<AddressType, Guid> UsageTypeIds = UsageTypes.ToDictionary(
        usageType => usageType.Name.FromJsonValue<AddressType>(),
        usageType => usageType.Id
    );

    private FakeContext Context { get; } = new();
    private RecordingLogger Logger { get; } = new();
    private TestService Subject { get; }

    public PostgresOrganisationServiceTests() => Subject = new TestService(Context, Logger);

    [Fact]
    public async Task CreateAsync_WithANewAddress_ShouldAddItAndSaveOnce()
    {
        var organisation = NewOrganisation(Item([AddressType.Registered, AddressType.Principal]));
        var candidate = organisation.Addresses[0].Address;

        var result = await CreatedAsync(organisation);

        Context.Saves.Should().ContainSingle().Which.Should().Equal((candidate, EntityState.Added));
        Subject.AddressLookups.Should().Be(1);
        result.Addresses.Should().AllSatisfy(link => link.Address.Should().BeSameAs(candidate));
    }

    [Fact]
    public async Task CreateAsync_WithTwoItemsHoldingTheSameAddress_ShouldLookItUpOnce()
    {
        var organisation = NewOrganisation(Item([AddressType.Registered]), Item([AddressType.Principal]));

        await Subject.CreateAsync(organisation, TestContext.Current.CancellationToken);

        Subject.AddressLookups.Should().Be(1);
        Context.Saves.Should().ContainSingle().Which.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateAsync_WithAStoredAddress_ShouldLinkTheStoredRowAndAddNoAddress()
    {
        var organisation = NewOrganisation(
            Item([AddressType.Registered, AddressType.Principal]),
            Item([AddressType.Correspondence]) with
            {
                AddressLine1 = "Mill Lane",
            }
        );
        var stored = StoredAddress();
        Subject.StoredAddresses.Enqueue(stored);

        var result = await CreatedAsync(organisation);

        var save = Context.Saves.Should().ContainSingle().Subject;
        save.Should().Contain((stored, EntityState.Unchanged));
        save.Where(entry => entry.State == EntityState.Added)
            .Should()
            .ContainSingle()
            .Which.Address.AddressLine1.Should()
            .Be("Mill Lane");
        result.Addresses.Take(2).Should().AllSatisfy(link => link.Address.Should().BeSameAs(stored));
        result.Addresses.Take(2).Should().AllSatisfy(link => link.AddressId.Should().Be(stored.Id));
    }

    [Fact]
    public async Task CreateAsync_ShouldSetTheNavigationsTheResponseNeeds()
    {
        var organisation = NewOrganisation(Item([AddressType.Registered, AddressType.Principal]));

        var result = await CreatedAsync(organisation);

        var response = result.ToResponse().Organisation;
        response.OrganisationType.Should().Be("LTD");
        response
            .Addresses.Should()
            .ContainSingle()
            .Which.AddressTypes.Should()
            .Equal(AddressType.Registered, AddressType.Principal);
    }

    [Fact]
    public async Task CreateAsync_WhenAConcurrentRequestStoredTheAddress_ShouldRetryOnceWithAFreshLookup()
    {
        var organisation = NewOrganisation(Item([AddressType.Registered, AddressType.Principal]));
        var candidate = organisation.Addresses[0].Address;
        var stored = StoredAddress();
        Subject.StoredAddresses.Enqueue(null);
        Subject.StoredAddresses.Enqueue(stored);
        Context.Failures.Enqueue(UniqueViolation("ux_address_values"));

        var result = await CreatedAsync(organisation);

        Subject.AddressLookups.Should().Be(2);
        Context.Saves.Should().HaveCount(2);
        Context.Saves[0].Should().Equal((candidate, EntityState.Added));
        Context.Saves[1].Should().Equal((stored, EntityState.Unchanged));
        result.Addresses.Should().AllSatisfy(link => link.Address.Should().BeSameAs(stored));
        result
            .ToResponse()
            .Organisation.Addresses.Should()
            .ContainSingle()
            .Which.AddressTypes.Should()
            .Equal(AddressType.Registered, AddressType.Principal);
    }

    [Fact]
    public async Task CreateAsync_WhenRetrying_ShouldKeepValidFrom()
    {
        var organisation = NewOrganisation(Item([AddressType.Registered]));
        Subject.StoredAddresses.Enqueue(null);
        Subject.StoredAddresses.Enqueue(StoredAddress());
        Context.Failures.Enqueue(UniqueViolation("ux_address_values"));

        var result = await CreatedAsync(organisation);

        // The endpoint sets ValidFrom as the London date before the first save; the retry must not reset it
        Context.Saves.Should().HaveCount(2);
        result.ValidFrom.Should().Be(GivenValidFrom);
        result.Addresses.Should().ContainSingle().Which.ValidFrom.Should().Be(GivenValidFrom);
    }

    [Fact]
    public async Task CreateAsync_WhenTheRetryFailsToo_ShouldThrow()
    {
        var organisation = NewOrganisation(Item([AddressType.Registered]));
        Context.Failures.Enqueue(UniqueViolation("ux_address_values"));
        Context.Failures.Enqueue(UniqueViolation("ux_address_values"));

        var act = () => Subject.CreateAsync(organisation, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<DbUpdateException>();
        Subject.AddressLookups.Should().Be(2);
        Context.Saves.Should().HaveCount(2);
    }

    // Keyed by name, so the theory's data is a serialisable string and each row is listed on its
    // own (xUnit1045); the exception is built in the test
    private static readonly Dictionary<string, Func<DbUpdateException>> FailuresByName = new()
    {
        ["another unique index"] = () => UniqueViolation("ux_organisation_address_current"),
        ["another error on ux_address_values"] = () => Failure(PostgresErrorCodes.CheckViolation, "ux_address_values"),
        ["a foreign key"] = () => Failure(PostgresErrorCodes.ForeignKeyViolation, "fk_organisation_address_address"),
        ["not from Postgres"] = () => new DbUpdateException("Failed"),
    };

    public static TheoryData<string> OtherFailures => [.. FailuresByName.Keys];

    [Theory]
    [MemberData(nameof(OtherFailures))]
    public async Task CreateAsync_WhenAnythingElseFails_ShouldThrowWithoutRetrying(string failureName)
    {
        var failure = FailuresByName[failureName]();
        var organisation = NewOrganisation(Item([AddressType.Registered]));
        Context.Failures.Enqueue(failure);

        var act = () => Subject.CreateAsync(organisation, TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<DbUpdateException>()).Which.Should().BeSameAs(failure);
        Subject.AddressLookups.Should().Be(1);
        Context.Saves.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateAsync_WhenTheNumberIsStored_ShouldGiveTheExistingIdAndSaveNothing()
    {
        var existingId = Guid.CreateVersion7();
        Subject.StoredOrganisationIds.Enqueue(existingId);
        var organisation = NewOrganisation(Item([AddressType.Registered]));

        var result = await Subject.CreateAsync(organisation, TestContext.Current.CancellationToken);

        result.Should().Be(new OrganisationAlreadyExists(existingId));
        Subject.OrganisationLookups.Should().Be(1);
        Subject.AddressLookups.Should().Be(0);
        Context.Saves.Should().BeEmpty();
        Context.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_WithoutANumber_ShouldCreateWithoutALookUp()
    {
        var organisation = NewOrganisation(Item([AddressType.Registered]));
        organisation.CompaniesHouseNumber = null;

        await CreatedAsync(organisation);

        Subject.OrganisationLookups.Should().Be(0);
        Context.Saves.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateAsync_WhenTheSaveBreaksTheNumberIndex_ShouldGiveTheExistingId()
    {
        var existingId = Guid.CreateVersion7();
        Subject.StoredOrganisationIds.Enqueue(null);
        Subject.StoredOrganisationIds.Enqueue(existingId);
        Context.Failures.Enqueue(UniqueViolation("ux_organisation_companies_house_number"));
        var organisation = NewOrganisation(Item([AddressType.Registered]));

        var result = await Subject.CreateAsync(organisation, TestContext.Current.CancellationToken);

        result.Should().Be(new OrganisationAlreadyExists(existingId));
        Subject.OrganisationLookups.Should().Be(2);
        Context.Saves.Should().ContainSingle();
        Context.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_WhenTheRetriedSaveBreaksTheNumberIndex_ShouldGiveTheExistingId()
    {
        var existingId = Guid.CreateVersion7();
        Subject.StoredOrganisationIds.Enqueue(null);
        Subject.StoredOrganisationIds.Enqueue(existingId);
        Context.Failures.Enqueue(UniqueViolation("ux_address_values"));
        Context.Failures.Enqueue(UniqueViolation("ux_organisation_companies_house_number"));
        var organisation = NewOrganisation(Item([AddressType.Registered]));

        var result = await Subject.CreateAsync(organisation, TestContext.Current.CancellationToken);

        result.Should().Be(new OrganisationAlreadyExists(existingId));
        Subject.OrganisationLookups.Should().Be(2);
        Context.Saves.Should().HaveCount(2);
        Context.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_WhenTheHolderIsGone_ShouldThrow()
    {
        var failure = UniqueViolation("ux_organisation_companies_house_number");
        Context.Failures.Enqueue(failure);
        var organisation = NewOrganisation(Item([AddressType.Registered]));

        var act = () => Subject.CreateAsync(organisation, TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<DbUpdateException>()).Which.Should().BeSameAs(failure);
        Subject.OrganisationLookups.Should().Be(2);
        Context.Saves.Should().ContainSingle();
        Context.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_WhenTheNumberIsStored_ShouldLogTheExistingIdWithoutTheNumber()
    {
        var existingId = Guid.CreateVersion7();
        Subject.StoredOrganisationIds.Enqueue(existingId);
        var organisation = NewOrganisation(Item([AddressType.Registered]));

        await Subject.CreateAsync(organisation, TestContext.Current.CancellationToken);

        ShouldHaveLoggedTheRefusal(existingId);
    }

    [Fact]
    public async Task CreateAsync_WhenTheSaveBreaksTheNumberIndex_ShouldLogTheExistingIdWithoutTheNumber()
    {
        var existingId = Guid.CreateVersion7();
        Subject.StoredOrganisationIds.Enqueue(null);
        Subject.StoredOrganisationIds.Enqueue(existingId);
        Context.Failures.Enqueue(UniqueViolation("ux_organisation_companies_house_number"));
        var organisation = NewOrganisation(Item([AddressType.Registered]));

        await Subject.CreateAsync(organisation, TestContext.Current.CancellationToken);

        ShouldHaveLoggedTheRefusal(existingId);
    }

    [Fact]
    public async Task UsageTypeIdsAsync_ShouldGiveTheIdOfEveryKind()
    {
        var ids = await Subject.UsageTypeIdsAsync(TestContext.Current.CancellationToken);

        ids.Should().BeEquivalentTo(UsageTypeIds);
    }

    [Fact]
    public async Task UsageTypeIdsAsync_WhenAKindHasNoRow_ShouldThrow()
    {
        Subject.UsageTypeRows.RemoveAll(usageType => usageType.Name == "AUDIT");

        var act = () => Subject.UsageTypeIdsAsync(TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*'AUDIT'*");
    }

    [Fact]
    public void GetAsync_ShouldReadOnlyLinksWithNoValidTo()
    {
        var sql = Subject.CurrentAddressesSql(Guid.NewGuid());

        sql.Split("valid_to IS NULL").Should().HaveCount(2);
    }

    [Fact]
    public async Task BulkGetAsync_WhenEveryIdIsFound_ShouldGiveTheOrganisations()
    {
        var first = StoredOrganisation();
        var second = StoredOrganisation();
        Subject.StoredOrganisations.AddRange([first, second]);

        var result = await Subject.BulkGetAsync([second.Id, first.Id], TestContext.Current.CancellationToken);

        result
            .Should()
            .BeOfType<OrganisationsFound>()
            .Which.Organisations.Should()
            .Equal(new[] { first, second }.OrderBy(organisation => organisation.Id));
    }

    [Fact]
    public async Task BulkGetAsync_WhenOneOfTwoIdsIsUnknown_ShouldGiveThatIdOnly()
    {
        var stored = StoredOrganisation();
        Subject.StoredOrganisations.Add(stored);
        var unknownId = Guid.CreateVersion7();

        var result = await Subject.BulkGetAsync([stored.Id, unknownId], TestContext.Current.CancellationToken);

        result.Should().BeOfType<OrganisationsNotFound>().Which.OrganisationIds.Should().Equal(unknownId);
    }

    [Fact]
    public async Task BulkGetAsync_WithARepeatedId_ShouldQueryItOnce()
    {
        var stored = StoredOrganisation();
        Subject.StoredOrganisations.Add(stored);

        var result = await Subject.BulkGetAsync([stored.Id, stored.Id], TestContext.Current.CancellationToken);

        Subject.OrganisationQueries.Should().ContainSingle().Which.Should().Equal(stored.Id);
        result.Should().BeOfType<OrganisationsFound>().Which.Organisations.Should().Equal(stored);
    }

    [Fact]
    public void BulkGetAsync_ShouldReadOnlyCurrentLinksInIdOrder()
    {
        var sql = Subject.OrganisationsWithIdsSql([Guid.NewGuid(), Guid.NewGuid()]);

        sql.Split("valid_to IS NULL").Should().HaveCount(2);
        sql.Should().MatchRegex(@"ORDER BY \w+\.id");
        // The collection include orders the SQL by id on its own, so only the query proves the order.
        // This checks the query's shape, not its result: a harmless rewrite of the query, such as
        // moving the OrderBy or renaming its lambda parameter, fails it, and is expected to update it
        Subject
            .OrganisationsWithIdsExpression([Guid.NewGuid()])
            .Should()
            .MatchRegex(@"\.OrderBy\((\w+) => \1\.Id\)");
    }

    private async Task<Organisation> CreatedAsync(Organisation organisation)
    {
        var result = await Subject.CreateAsync(organisation, TestContext.Current.CancellationToken);

        return result.Should().BeOfType<OrganisationCreated>().Subject.Organisation;
    }

    private void ShouldHaveLoggedTheRefusal(Guid existingId)
    {
        Logger
            .Entries.Should()
            .ContainSingle(entry => entry.Message.Contains("Create refused"))
            .Which.Should()
            .Be(
                (
                    LogLevel.Information,
                    $"Create refused: organisation '{existingId}' already holds the Companies House number"
                )
            );
        Logger.Entries.Should().NotContain(entry => entry.Message.Contains("12345678"));
    }

    private static Organisation NewOrganisation(params AddressRequest[] items) =>
        new OrganisationRequest
        {
            Name = "Acme Waste Ltd",
            CompaniesHouseNumber = "12345678",
            RegulatorNation = "GB-ENG",
            OrganisationType = "LTD",
            Addresses = [.. items],
        }.ToEntity(OrganisationTypeId, UsageTypeIds, GivenValidFrom);

    private static AddressRequest Item(List<AddressType> addressTypes) =>
        new()
        {
            AddressTypes = addressTypes,
            AddressLine1 = "12A High Street",
            TownOrCity = "Testville",
            Postcode = "AB1 2CD",
            CountryIso = "GB",
        };

    private static Organisation StoredOrganisation() =>
        new()
        {
            Id = Guid.CreateVersion7(),
            Name = "Acme Waste Ltd",
            RegulatorNation = "GB-ENG",
            ValidFrom = GivenValidFrom,
        };

    // A fresh instance per look-up, as a query returns
    private static Address StoredAddress() =>
        new()
        {
            Id = Guid.CreateVersion7(),
            AddressLine1 = "12A High Street",
            TownOrCity = "Testville",
            Postcode = "AB1 2CD",
            CountryIso = "GB",
        };

    private static DbUpdateException UniqueViolation(string constraintName) =>
        Failure(PostgresErrorCodes.UniqueViolation, constraintName);

    private static DbUpdateException Failure(string sqlState, string constraintName) =>
        new(
            "An error occurred while saving the entity changes.",
            new PostgresException("Failed", "ERROR", "ERROR", sqlState, constraintName: constraintName)
        );

    private sealed class FakeContext()
        : PostgresDbContext(
            new DbContextOptionsBuilder<PostgresDbContext>()
                .UseNpgsql("Host=127.0.0.1;Database=waste_organisations")
                .Options
        )
    {
        public Queue<DbUpdateException> Failures { get; } = new();

        /// <summary>The addresses tracked at each save, with their state.</summary>
        public List<List<(Address Address, EntityState State)>> Saves { get; } = [];

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            Saves.Add(ChangeTracker.Entries<Address>().Select(entry => (entry.Entity, entry.State)).ToList());

            if (Failures.TryDequeue(out var failure))
                throw failure;

            return Task.FromResult(0);
        }
    }

    private sealed class RecordingLogger : ILogger<PostgresOrganisationService>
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
        : PostgresOrganisationService(context, logger)
    {
        public List<AddressUsageType> UsageTypeRows { get; } =
            UsageTypes.Select(usageType => new AddressUsageType { Id = usageType.Id, Name = usageType.Name }).ToList();

        /// <summary>What each address look-up finds, in turn; nothing once empty.</summary>
        public Queue<Address?> StoredAddresses { get; } = new();

        public int AddressLookups { get; private set; }

        /// <summary>What each organisation look-up by number finds, in turn; nothing once empty.</summary>
        public Queue<Guid?> StoredOrganisationIds { get; } = new();

        public int OrganisationLookups { get; private set; }

        public string CurrentAddressesSql(Guid id) => OrganisationWithCurrentAddresses(id).ToQueryString();

        /// <summary>The rows the organisations query finds, filtered by id and ordered by id, as the query does.</summary>
        public List<Organisation> StoredOrganisations { get; } = [];

        /// <summary>The ids of each organisations query, in turn.</summary>
        public List<IReadOnlyCollection<Guid>> OrganisationQueries { get; } = [];

        public string OrganisationsWithIdsSql(IReadOnlyCollection<Guid> ids) =>
            OrganisationsWithIds(ids).ToQueryString();

        public string OrganisationsWithIdsExpression(IReadOnlyCollection<Guid> ids) =>
            OrganisationsWithIds(ids).Expression.ToString();

        protected override Task<List<Organisation>> FindOrganisationsAsync(
            IReadOnlyCollection<Guid> ids,
            CancellationToken cancellationToken
        )
        {
            OrganisationQueries.Add(ids);

            return Task.FromResult(
                StoredOrganisations
                    .Where(organisation => ids.Contains(organisation.Id))
                    .OrderBy(organisation => organisation.Id)
                    .ToList()
            );
        }

        protected override Task<OrganisationType?> FindOrganisationTypeAsync(
            Guid id,
            CancellationToken cancellationToken
        ) => Task.FromResult<OrganisationType?>(new OrganisationType { Id = id, Code = "LTD" });

        protected override Task<List<AddressUsageType>> LoadUsageTypesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(
                UsageTypeRows
                    .Select(usageType => new AddressUsageType { Id = usageType.Id, Name = usageType.Name })
                    .ToList()
            );

        protected override Task<Address?> FindAddressAsync(Address candidate, CancellationToken cancellationToken)
        {
            AddressLookups++;

            return Task.FromResult(StoredAddresses.TryDequeue(out var stored) ? stored : null);
        }

        protected override Task<Guid?> FindOrganisationIdAsync(
            string companiesHouseNumber,
            CancellationToken cancellationToken
        )
        {
            OrganisationLookups++;

            return Task.FromResult(StoredOrganisationIds.TryDequeue(out var stored) ? stored : null);
        }
    }
}
