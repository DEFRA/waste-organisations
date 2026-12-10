using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Address = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Address;
using Organisation = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Organisation;

namespace Defra.WasteOrganisations.Api.Tests.Endpoints.Organisations;

public static class OrganisationData
{
    private static readonly DateTime s_created = new(2026, 11, 4, 12, 0, 0, DateTimeKind.Utc);

    public static Guid Id { get; } = new("26647e8d-176e-440e-b7e4-75a9252cbd4b");

    // ValidFrom, CreatedAt and UpdatedAt are set where a row has them,
    // so the snapshot shows that none of them reaches the response
    public static Organisation WithFullDetails(Guid id, string name)
    {
        var organisationType = new OrganisationType { Id = Guid.NewGuid(), Code = "LTD" };
        var organisation = new Organisation
        {
            Id = id,
            Name = name,
            TradingName = "Acme",
            CompaniesHouseNumber = "12345678",
            RegulatorNation = "GB-ENG",
            OrganisationTypeId = organisationType.Id,
            OrganisationType = organisationType,
            ValidFrom = DateOnly.FromDateTime(s_created),
            CreatedAt = s_created,
            UpdatedAt = s_created,
        };
        var millHouse = new Address
        {
            Id = Guid.NewGuid(),
            AddressLine1 = "Unit 4, Mill House",
            AddressLine2 = "12A High Street",
            TownOrCity = "Testville",
            County = "Testshire",
            Postcode = "AB1 2CD",
            CountryIso = "GB",
            CreatedAt = s_created,
            UpdatedAt = s_created,
        };
        var harbourRoad = new Address
        {
            Id = Guid.NewGuid(),
            AddressLine1 = "12 Harbour Road",
            TownOrCity = "Hong Kong",
            CountryIso = "HK",
            CreatedAt = s_created,
            UpdatedAt = s_created,
        };

        organisation.Addresses.Add(Link(organisation, millHouse, "REGISTERED"));
        organisation.Addresses.Add(Link(organisation, millHouse, "PRINCIPAL"));
        organisation.Addresses.Add(Link(organisation, harbourRoad, "CORRESPONDENCE"));

        return organisation;
    }

    private static OrganisationAddress Link(Organisation organisation, Address address, string usageType)
    {
        var addressUsageType = new AddressUsageType { Id = Guid.NewGuid(), Name = usageType };

        return new OrganisationAddress
        {
            Id = Guid.NewGuid(),
            OrganisationId = organisation.Id,
            Organisation = organisation,
            AddressId = address.Id,
            Address = address,
            UsageTypeId = addressUsageType.Id,
            UsageType = addressUsageType,
            ValidFrom = DateOnly.FromDateTime(s_created),
            CreatedAt = s_created,
            UpdatedAt = s_created,
        };
    }
}
