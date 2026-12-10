using Defra.WasteOrganisations.Api.Data.Postgres.Entities;

namespace Defra.WasteOrganisations.Api.Tests.Mapping;

internal static class StoredOrganisations
{
    private static readonly Guid OrganisationTypeId = Guid.NewGuid();
    private static readonly DateOnly ValidFrom = new(2026, 11, 2);

    internal static Address StoredAddress(string addressLine1) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            AddressLine1 = addressLine1,
            TownOrCity = "Testville",
            Postcode = "AB1 2CD",
            CountryIso = "GB",
        };

    internal static Organisation OrganisationWithAddresses(params (Address Address, string UsageType)[] links)
    {
        var organisation = new Organisation
        {
            Id = Guid.CreateVersion7(),
            Name = "Acme Waste Ltd",
            CompaniesHouseNumber = "12345678",
            RegulatorNation = "GB-ENG",
            OrganisationTypeId = OrganisationTypeId,
            OrganisationType = new OrganisationType { Id = OrganisationTypeId, Code = "LTD" },
            ValidFrom = ValidFrom,
        };

        foreach (var (address, usageType) in links)
            organisation.Addresses.Add(
                new OrganisationAddress
                {
                    Id = Guid.CreateVersion7(),
                    Organisation = organisation,
                    Address = address,
                    AddressId = address.Id,
                    UsageType = new AddressUsageType { Id = Guid.NewGuid(), Name = usageType },
                    ValidFrom = ValidFrom,
                }
            );

        return organisation;
    }
}
