using System.Data;
using System.Data.Common;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Defra.WasteOrganisations.Api.Tests.Services;

// The real look-ups run on a context whose connection never opens; OperatorLookup and SchemeLookup answer
// them and the save is faked. Api.IntegrationTests prove the queries and the row against Postgres
public class ComplianceSchemeServiceTests
{
    private OperatorLookup Lookup { get; } = new();
    private SchemeLookup Schemes { get; } = new();
    private FakeContext Context { get; }
    private RecordingLogger Logger { get; } = new();
    private ComplianceSchemeService Subject { get; }

    public ComplianceSchemeServiceTests()
    {
        Context = new FakeContext(Lookup, Schemes);
        Subject = new ComplianceSchemeService(Context, Logger);
    }

    [Fact]
    public async Task CreateAsync_WhenNoOrganisationHasTheOperatorId_ShouldGiveOperatorOrganisationNotFoundAndSaveNothing()
    {
        Lookup.Stored = false;
        var scheme = Scheme();

        var result = await Subject.CreateAsync(scheme, TestContext.Current.CancellationToken);

        result.Should().BeOfType<OperatorOrganisationNotFound>();
        Context.Saves.Should().BeEmpty();
        Context.ChangeTracker.Entries().Should().BeEmpty();
        Logger.Entries.Should().BeEmpty();
        Lookup.Commands.Should().ContainSingle().Which.Should().Contain(scheme.OperatorOrganisationId);
    }

    [Fact]
    public async Task CreateAsync_WhenTheOperatorIsStored_ShouldSaveTheSchemeOnceAndLogItsIdOnly()
    {
        Lookup.Stored = true;
        var scheme = Scheme();

        var result = await Subject.CreateAsync(scheme, TestContext.Current.CancellationToken);

        result.Should().BeOfType<ComplianceSchemeCreated>().Which.Scheme.Should().BeSameAs(scheme);
        var saved = Context.Saves.Should().ContainSingle().Which.Should().ContainSingle().Subject;
        saved.Scheme.Should().BeSameAs(scheme);
        saved.State.Should().Be(EntityState.Added);
        Logger.Entries.Should().NotContain(entry => entry.Message.Contains(scheme.Name));
        var entry = Logger.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Information);
        entry.Message.Should().Be($"Created compliance scheme with id '{scheme.Id}'");
    }

    [Fact]
    public async Task CreateAsync_WhenASchemeHoldsTheFourValues_ShouldRefuseWithItsIdAndSaveNothing()
    {
        Lookup.Stored = true;
        var existingId = Guid.CreateVersion7();
        Schemes.Holders.Enqueue(existingId);
        var scheme = Scheme();

        var result = await Subject.CreateAsync(scheme, TestContext.Current.CancellationToken);

        result.Should().Be(new ComplianceSchemeAlreadyExists(existingId));
        Context.Saves.Should().BeEmpty();
        Context.ChangeTracker.Entries().Should().BeEmpty();
        Logger.Entries.Should().NotContain(entry => entry.Message.Contains(scheme.Name));
        var entry = Logger.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Information);
        entry.Message.Should().Be($"Create refused: compliance scheme '{existingId}' already holds these values");
        Schemes
            .Commands.Should()
            .ContainSingle()
            .Which.Should()
            .Contain([scheme.OperatorOrganisationId, scheme.Service, scheme.RegulatorNation, scheme.Name]);
    }

    [Fact]
    public async Task CreateAsync_WhenTheSaveViolatesTheIdentityIndex_ShouldRefuseAfterAFreshLookUp()
    {
        Lookup.Stored = true;
        Context.Failures.Enqueue(UniqueViolation("ux_compliance_scheme_identity"));
        var holderId = Guid.CreateVersion7();
        Schemes.Holders.Enqueue(null);
        Schemes.Holders.Enqueue(holderId);
        var scheme = Scheme();

        var result = await Subject.CreateAsync(scheme, TestContext.Current.CancellationToken);

        result.Should().Be(new ComplianceSchemeAlreadyExists(holderId));
        Context.Saves.Should().ContainSingle().Which.Should().ContainSingle().Which.Scheme.Should().BeSameAs(scheme);
        Context.ChangeTracker.Entries().Should().BeEmpty();
        Schemes.Commands.Should().HaveCount(2);
        Logger.Entries.Should().NotContain(entry => entry.Message.Contains(scheme.Name));
        var entry = Logger.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Information);
        entry.Message.Should().Be($"Create refused: compliance scheme '{holderId}' already holds these values");
    }

    [Fact]
    public async Task CreateAsync_WhenTheHolderIsGone_ShouldThrowTheViolation()
    {
        Lookup.Stored = true;
        var violation = UniqueViolation("ux_compliance_scheme_identity");
        Context.Failures.Enqueue(violation);

        var act = () => Subject.CreateAsync(Scheme(), TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<DbUpdateException>()).Which.Should().BeSameAs(violation);
        Logger.Entries.Should().BeEmpty();
    }

    private static ComplianceScheme Scheme() =>
        new()
        {
            Id = Guid.CreateVersion7(),
            OperatorOrganisationId = Guid.CreateVersion7(),
            Name = "Northern Packaging Scheme",
            Service = WasteServiceCodes.Rpd,
            RegulatorNation = "GB-ENG",
            ValidFrom = new DateOnly(2026, 12, 29),
        };

    private static DbUpdateException UniqueViolation(string constraintName) =>
        new(
            "An error occurred while saving the entity changes.",
            new PostgresException(
                "Failed",
                "ERROR",
                "ERROR",
                PostgresErrorCodes.UniqueViolation,
                constraintName: constraintName
            )
        );

    private sealed class NoOpenConnectionInterceptor : DbConnectionInterceptor
    {
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(InterceptionResult.Suppress());
    }

    private sealed class OperatorLookup : DbCommandInterceptor
    {
        /// <summary>Whether an organisation has the operator id; the one row of each look-up holds it.</summary>
        public bool Stored { get; set; }

        /// <summary>The parameter values of each command, in call order.</summary>
        public List<List<object?>> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.Contains(SchemeLookup.Table))
                return ValueTask.FromResult(result);

            Commands.Add(command.Parameters.Cast<DbParameter>().Select(parameter => parameter.Value).ToList());

            var rows = new DataTable();
            rows.Columns.Add("exists", typeof(bool));
            rows.Rows.Add(Stored);

            return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(rows.CreateDataReader()));
        }
    }

    private sealed class SchemeLookup : DbCommandInterceptor
    {
        public const string Table = "compliance_scheme";

        /// <summary>The id each look-up finds, in call order; a null or a missing entry finds no scheme.</summary>
        public Queue<Guid?> Holders { get; } = new();

        /// <summary>The parameter values of each command, in call order.</summary>
        public List<List<object?>> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!command.CommandText.Contains(Table))
                return ValueTask.FromResult(result);

            Commands.Add(command.Parameters.Cast<DbParameter>().Select(parameter => parameter.Value).ToList());

            var rows = new DataTable();
            rows.Columns.Add("id", typeof(Guid));
            if (Holders.TryDequeue(out var holder) && holder is { } id)
                rows.Rows.Add(id);

            return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(rows.CreateDataReader()));
        }
    }

    private sealed class FakeContext(OperatorLookup lookup, SchemeLookup schemes)
        : PostgresDbContext(
            new DbContextOptionsBuilder<PostgresDbContext>()
                .UseNpgsql("Host=127.0.0.1;Database=waste_organisations")
                .AddInterceptors(new NoOpenConnectionInterceptor(), lookup, schemes)
                .Options
        )
    {
        /// <summary>The failure each save throws, in call order; a missing entry lets the save succeed.</summary>
        public Queue<DbUpdateException> Failures { get; } = new();

        /// <summary>The schemes tracked at each save, with their state.</summary>
        public List<List<(ComplianceScheme Scheme, EntityState State)>> Saves { get; } = [];

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            Saves.Add(ChangeTracker.Entries<ComplianceScheme>().Select(entry => (entry.Entity, entry.State)).ToList());

            if (Failures.TryDequeue(out var failure))
                throw failure;

            ChangeTracker.AcceptAllChanges();

            return Task.FromResult(0);
        }
    }

    private sealed class RecordingLogger : ILogger<ComplianceSchemeService>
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
}
