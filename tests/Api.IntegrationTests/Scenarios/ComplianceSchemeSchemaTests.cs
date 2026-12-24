using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace Defra.WasteOrganisations.Api.IntegrationTests.Scenarios;

public class ComplianceSchemeSchemaTests : IntegrationTestBase
{
    private const string SchemeName = "Acme Compliance Scheme";
    private static readonly DateOnly SchemeDate = new(2026, 4, 1);

    public static TheoryData<string> ServiceCodes => new(WasteServiceCodes.All);

    // valid_from is the date the caller gives, not the time of the save: TimestampInterceptor sets
    // created_at and updated_at from the clock and leaves valid_from as given
    [Fact]
    public async Task ComplianceScheme_WithGivenValidFrom_RoundTrips()
    {
        var saved = new DateTimeOffset(2026, 10, 19, 9, 30, 0, TimeSpan.Zero);
        await using var provider = BuildServiceProvider(new FakeTimeProvider(saved));
        var operatorOrganisation = NewOrganisation();
        await SaveOrganisationAsync(provider, operatorOrganisation);

        var scheme = NewScheme(operatorOrganisation.Id);
        await SaveSchemeAsync(provider, scheme);

        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        var read = await context.ComplianceSchemes.SingleAsync(
            s => s.Id == scheme.Id,
            TestContext.Current.CancellationToken
        );

        read.OperatorOrganisationId.Should().Be(operatorOrganisation.Id);
        read.Name.Should().Be(scheme.Name);
        read.Service.Should().Be(WasteServiceCodes.Rpd);
        read.RegulatorNation.Should().Be("GB-ENG");
        read.ValidFrom.Should().Be(SchemeDate);
        read.ValidTo.Should().BeNull();
        read.CreatedAt.Should().Be(saved.UtcDateTime);
        read.UpdatedAt.Should().Be(saved.UtcDateTime);
    }

    [Fact]
    public async Task ComplianceScheme_WithUnknownOperator_IsRejectedByForeignKey()
    {
        await using var provider = BuildServiceProvider();

        var save = () => SaveSchemeAsync(provider, NewScheme(Guid.CreateVersion7()));
        await ShouldViolateAsync(save, "fk_compliance_scheme_operator_organisation");
    }

    [Fact]
    public async Task DeletingOrganisationWithAScheme_IsRejectedByRestrict()
    {
        await using var provider = BuildServiceProvider();
        var operatorOrganisation = NewOrganisation();
        await SaveOrganisationAsync(provider, operatorOrganisation);
        await SaveSchemeAsync(provider, NewScheme(operatorOrganisation.Id));

        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        var toDelete = await context.Organisations.SingleAsync(
            o => o.Id == operatorOrganisation.Id,
            TestContext.Current.CancellationToken
        );
        context.Organisations.Remove(toDelete);

        var save = async () => await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        await ShouldViolateAsync(save, "fk_compliance_scheme_operator_organisation");
    }

    // DWT is a waste service this story does not support, and the check refuses lower case rpd too
    [Theory]
    [InlineData("   ", WasteServiceCodes.Rpd, "GB-ENG", "ck_compliance_scheme_name")]
    [InlineData(SchemeName, "DWT", "GB-ENG", "ck_compliance_scheme_service")]
    [InlineData(SchemeName, "rpd", "GB-ENG", "ck_compliance_scheme_service")]
    [InlineData(SchemeName, WasteServiceCodes.Rpd, "GB-XXX", "ck_compliance_scheme_regulator_nation")]
    public async Task ComplianceScheme_WithInvalidValue_IsRejectedByCheckConstraint(
        string name,
        string service,
        string regulatorNation,
        string constraintName
    )
    {
        await using var provider = BuildServiceProvider();
        var operatorOrganisation = NewOrganisation();
        await SaveOrganisationAsync(provider, operatorOrganisation);
        var scheme = NewScheme(operatorOrganisation.Id);
        scheme.Name = name;
        scheme.Service = service;
        scheme.RegulatorNation = regulatorNation;

        var save = () => SaveSchemeAsync(provider, scheme);
        await ShouldViolateAsync(save, constraintName);
    }

    [Fact]
    public async Task ComplianceScheme_WithValidToBeforeValidFrom_IsRejectedByCheckConstraint()
    {
        await using var provider = BuildServiceProvider();
        var operatorOrganisation = NewOrganisation();
        await SaveOrganisationAsync(provider, operatorOrganisation);
        var scheme = NewScheme(operatorOrganisation.Id);
        scheme.ValidTo = scheme.ValidFrom.AddDays(-1);

        var save = () => SaveSchemeAsync(provider, scheme);
        await ShouldViolateAsync(save, "ck_compliance_scheme_valid_to");
    }

    // ck_compliance_scheme_service holds the same codes as WasteServiceCodes.All
    [Theory]
    [MemberData(nameof(ServiceCodes))]
    public async Task ComplianceScheme_WithServiceInWasteServiceCodes_IsAccepted(string service)
    {
        await using var provider = BuildServiceProvider();
        var operatorOrganisation = NewOrganisation();
        await SaveOrganisationAsync(provider, operatorOrganisation);
        var scheme = NewScheme(operatorOrganisation.Id);
        scheme.Service = service;

        var save = () => SaveSchemeAsync(provider, scheme);
        await save.Should().NotThrowAsync();
    }

    // The other cases store GB-ENG and GB-SCT
    [Theory]
    [InlineData("GB-WLS")]
    [InlineData("GB-NIR")]
    public async Task ComplianceScheme_WithRegulatorNationWalesOrNorthernIreland_IsAccepted(string regulatorNation)
    {
        await using var provider = BuildServiceProvider();
        var operatorOrganisation = NewOrganisation();
        await SaveOrganisationAsync(provider, operatorOrganisation);
        var scheme = NewScheme(operatorOrganisation.Id);
        scheme.RegulatorNation = regulatorNation;

        var save = () => SaveSchemeAsync(provider, scheme);
        await save.Should().NotThrowAsync();
    }

    [Fact]
    public async Task ComplianceScheme_WithValidToEqualToValidFrom_IsAccepted()
    {
        await using var provider = BuildServiceProvider();
        var operatorOrganisation = NewOrganisation();
        await SaveOrganisationAsync(provider, operatorOrganisation);
        var scheme = NewScheme(operatorOrganisation.Id);
        scheme.ValidTo = scheme.ValidFrom;

        var save = () => SaveSchemeAsync(provider, scheme);
        await save.Should().NotThrowAsync();
    }

    // ux_compliance_scheme_identity compares lower(name), so a name that differs only in case is the same name
    [Theory]
    [InlineData(SchemeName)]
    [InlineData("ACME COMPLIANCE SCHEME")]
    public async Task SecondScheme_WithTheSameFourValues_IsRejectedByUniqueIndex(string secondName)
    {
        await using var provider = BuildServiceProvider();
        var operatorOrganisation = NewOrganisation();
        await SaveOrganisationAsync(provider, operatorOrganisation);
        await SaveSchemeAsync(provider, NewScheme(operatorOrganisation.Id));
        var second = NewScheme(operatorOrganisation.Id);
        second.Name = secondName;

        var save = () => SaveSchemeAsync(provider, second);
        await ShouldViolateAsync(save, "ux_compliance_scheme_identity");
    }

    [Theory]
    [InlineData(SchemeName, "GB-SCT", true)]
    [InlineData("Other Compliance Scheme", "GB-ENG", true)]
    [InlineData(SchemeName, "GB-ENG", false)]
    public async Task SecondScheme_DifferingInOneValue_IsAccepted(
        string secondName,
        string secondRegulatorNation,
        bool sameOperator
    )
    {
        await using var provider = BuildServiceProvider();
        var firstOperator = NewOrganisation();
        await SaveOrganisationAsync(provider, firstOperator);
        await SaveSchemeAsync(provider, NewScheme(firstOperator.Id));
        var secondOperator = sameOperator ? firstOperator : NewOrganisation();
        if (!sameOperator)
        {
            await SaveOrganisationAsync(provider, secondOperator);
        }
        var second = NewScheme(secondOperator.Id);
        second.Name = secondName;
        second.RegulatorNation = secondRegulatorNation;

        var save = () => SaveSchemeAsync(provider, second);
        await save.Should().NotThrowAsync();
    }

    // Clears the tables partway through a run. Safe only while every Postgres test class is in the
    // "Integration Tests" collection, so no other test is running (spec 0009, "Tests")
    [Fact]
    public async Task ClearAsync_AfterASchemeIsStored_ShouldEmptyComplianceScheme()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var provider = BuildServiceProvider();
        var operatorOrganisation = NewOrganisation();
        await SaveOrganisationAsync(provider, operatorOrganisation);
        await SaveSchemeAsync(provider, NewScheme(operatorOrganisation.Id));
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        (await context.ComplianceSchemes.AnyAsync(cancellationToken)).Should().BeTrue();

        await PostgresTestDataFixture.ClearAsync(context, cancellationToken);

        (await context.ComplianceSchemes.AnyAsync(cancellationToken)).Should().BeFalse();
    }

    private static async Task SaveOrganisationAsync(ServiceProvider provider, Organisation organisation)
    {
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        context.Organisations.Add(organisation);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task SaveSchemeAsync(ServiceProvider provider, ComplianceScheme scheme)
    {
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        context.ComplianceSchemes.Add(scheme);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static Organisation NewOrganisation() =>
        new()
        {
            Id = Guid.CreateVersion7(),
            Name = "Acme Packaging Ltd",
            RegulatorNation = "GB-ENG",
            ValidFrom = SchemeDate,
        };

    private static ComplianceScheme NewScheme(Guid operatorOrganisationId) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            OperatorOrganisationId = operatorOrganisationId,
            Name = SchemeName,
            Service = WasteServiceCodes.Rpd,
            RegulatorNation = "GB-ENG",
            ValidFrom = SchemeDate,
        };

    // Naming the constraint keeps a test from passing because another constraint rejected the row first
    private static async Task ShouldViolateAsync(Func<Task> save, string constraintName)
    {
        var thrown = await save.Should().ThrowAsync<DbUpdateException>();
        thrown
            .Which.InnerException.Should()
            .BeOfType<PostgresException>()
            .Which.ConstraintName.Should()
            .Be(constraintName);
    }
}
