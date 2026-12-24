using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Defra.WasteOrganisations.Api.Tests.Data;

// Builds the EF model on the Npgsql provider without a database: neither building the model nor
// adding to the change tracker opens a connection. Api.IntegrationTests prove the mapping against
// the Liquibase schema; these pin it where Sonar measures coverage
public class PostgresDbContextModelTests
{
    public static TheoryData<Type, string, string[]> Mappings =>
        new()
        {
            {
                typeof(Organisation),
                "organisation",
                [
                    "id",
                    "name",
                    "trading_name",
                    "companies_house_number",
                    "regulator_nation",
                    "organisation_type_id",
                    "valid_from",
                    "valid_to",
                    "created_at",
                    "updated_at",
                ]
            },
            { typeof(OrganisationType), "organisation_type", ["id", "code"] },
            { typeof(AddressUsageType), "address_usagetype", ["id", "name"] },
            {
                typeof(Address),
                "address",
                [
                    "id",
                    "address_line_1",
                    "address_line_2",
                    "town_or_city",
                    "county",
                    "postcode",
                    "country_iso",
                    "created_at",
                    "updated_at",
                ]
            },
            {
                typeof(OrganisationAddress),
                "organisation_address",
                [
                    "id",
                    "organisation_id",
                    "address_id",
                    "usage_type_id",
                    "valid_from",
                    "valid_to",
                    "created_at",
                    "updated_at",
                ]
            },
            {
                typeof(Subsidiary),
                "subsidiary",
                [
                    "id",
                    "parent_organisation_id",
                    "child_organisation_id",
                    "external_subsidiary_id",
                    "service",
                    "valid_from",
                    "valid_to",
                    "created_at",
                    "updated_at",
                ]
            },
            {
                typeof(ComplianceScheme),
                "compliance_scheme",
                [
                    "id",
                    "operator_organisation_id",
                    "name",
                    "service",
                    "regulator_nation",
                    "valid_from",
                    "valid_to",
                    "created_at",
                    "updated_at",
                ]
            },
        };

    [Theory]
    [MemberData(nameof(Mappings))]
    public void Entity_ShouldMapToTableAndColumns(Type clrType, string table, string[] columns)
    {
        using var context = CreateContext();
        var entityType = context.Model.FindEntityType(clrType)!;
        var storeObject = StoreObjectIdentifier.Table(table);

        entityType.GetTableName().Should().Be(table);
        entityType.GetProperties().Select(p => p.GetColumnName(storeObject)).Should().BeEquivalentTo(columns);
    }

    [Fact]
    public void Keys_ShouldBeSetByTheApplication()
    {
        using var context = CreateContext();

        context
            .Model.GetEntityTypes()
            .SelectMany(e => e.FindPrimaryKey()!.Properties)
            .Should()
            .AllSatisfy(p => p.ValueGenerated.Should().Be(ValueGenerated.Never));
    }

    [Fact]
    public void ForeignKeys_ShouldRestrictDelete()
    {
        using var context = CreateContext();

        var foreignKeys = context.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()).ToList();

        foreignKeys.Should().HaveCount(7);
        foreignKeys.Should().AllSatisfy(fk => fk.DeleteBehavior.Should().Be(DeleteBehavior.Restrict));
    }

    // Mirrors ux_address_values from db.changelog-1.4.xml: an address is stored once and shared,
    // so the model must know the six parts are unique with nulls not distinct. NULLS NOT DISTINCT
    // is a design-time annotation, absent from the runtime model, so the design-time model is read
    [Fact]
    public void Address_ShouldHaveUniqueIndexOverTheSixParts()
    {
        using var context = CreateContext();
        var entityType = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Address))!;

        var index = entityType.GetIndexes().Single(i => i.GetDatabaseName() == "ux_address_values");

        index.IsUnique.Should().BeTrue();
        index.GetAreNullsDistinct().Should().BeFalse();
        index
            .Properties.Select(p => p.GetColumnName())
            .Should()
            .Equal("address_line_1", "address_line_2", "town_or_city", "county", "postcode", "country_iso");
    }

    [Fact]
    public void Organisation_ShouldHaveUniqueFilteredIndexOnCompaniesHouseNumber()
    {
        using var context = CreateContext();
        var entityType = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Organisation))!;

        var index = entityType
            .GetIndexes()
            .Single(i => i.GetDatabaseName() == "ux_organisation_companies_house_number");

        index.IsUnique.Should().BeTrue();
        index.GetFilter().Should().Be("companies_house_number IS NOT NULL");
        index.Properties.Select(p => p.GetColumnName()).Should().Equal("companies_house_number");
    }

    [Fact]
    public void Organisation_ShouldMapValidFromAndValidToAsDates()
    {
        using var context = CreateContext();
        var entityType = context.Model.FindEntityType(typeof(Organisation))!;

        entityType.FindProperty(nameof(Organisation.ValidFrom))!.GetColumnType().Should().Be("date");
        entityType.FindProperty(nameof(Organisation.ValidTo))!.GetColumnType().Should().Be("date");
    }

    [Fact]
    public void OrganisationAddress_ShouldMapValidFromAndValidToAsDates()
    {
        using var context = CreateContext();
        var entityType = context.Model.FindEntityType(typeof(OrganisationAddress))!;

        entityType.FindProperty(nameof(OrganisationAddress.ValidFrom))!.GetColumnType().Should().Be("date");
        entityType.FindProperty(nameof(OrganisationAddress.ValidTo))!.GetColumnType().Should().Be("date");
    }

    [Fact]
    public void Subsidiary_ShouldMapValidFromAndValidToAsDates()
    {
        using var context = CreateContext();
        var entityType = context.Model.FindEntityType(typeof(Subsidiary))!;

        entityType.FindProperty(nameof(Subsidiary.ValidFrom))!.GetColumnType().Should().Be("date");
        entityType.FindProperty(nameof(Subsidiary.ValidTo))!.GetColumnType().Should().Be("date");
    }

    [Fact]
    public void ComplianceScheme_ShouldMapValidFromAndValidToAsDates()
    {
        using var context = CreateContext();
        var entityType = context.Model.FindEntityType(typeof(ComplianceScheme))!;

        entityType.FindProperty(nameof(ComplianceScheme.ValidFrom))!.GetColumnType().Should().Be("date");
        entityType.FindProperty(nameof(ComplianceScheme.ValidTo))!.GetColumnType().Should().Be("date");
    }

    [Fact]
    public void Subsidiary_ShouldHaveUniqueFilteredIndexOnCurrentLink()
    {
        using var context = CreateContext();
        var entityType = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Subsidiary))!;

        var index = entityType.GetIndexes().Single(i => i.GetDatabaseName() == "ux_subsidiary_current");

        index.IsUnique.Should().BeTrue();
        index.GetFilter().Should().Be("valid_to IS NULL");
        index.Properties.Select(p => p.GetColumnName()).Should().Equal("child_organisation_id", "service");
    }

    [Fact]
    public void Organisation_WhenAdded_ShouldFixUpForeignKeysFromNavigations()
    {
        using var context = CreateContext();
        var usageType = new AddressUsageType { Id = Guid.CreateVersion7(), Name = "REGISTERED" };
        var organisation = new Organisation
        {
            Id = Guid.CreateVersion7(),
            Name = "Organisation",
            RegulatorNation = "GB-ENG",
            ValidFrom = new DateOnly(2026, 7, 1),
            OrganisationType = new OrganisationType { Id = Guid.CreateVersion7(), Code = "LTD" },
        };
        var address = new Address { Id = Guid.CreateVersion7() };
        organisation.Addresses.Add(
            new OrganisationAddress
            {
                Id = Guid.CreateVersion7(),
                ValidFrom = new DateOnly(2026, 7, 1),
                Address = address,
                UsageType = usageType,
            }
        );

        context.Organisations.Add(organisation);

        organisation.OrganisationTypeId.Should().Be(organisation.OrganisationType.Id);
        var organisationAddress = organisation.Addresses.Single();
        organisationAddress.OrganisationId.Should().Be(organisation.Id);
        organisationAddress.AddressId.Should().Be(address.Id);
        organisationAddress.UsageTypeId.Should().Be(usageType.Id);
        organisationAddress.Organisation.Should().BeSameAs(organisation);
    }

    private static PostgresDbContext CreateContext() =>
        new(
            new DbContextOptionsBuilder<PostgresDbContext>()
                .UseNpgsql("Host=127.0.0.1;Database=waste_organisations")
                .Options
        );
}
