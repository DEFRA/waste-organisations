using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Dtos.Validation;
using Defra.WasteOrganisations.Api.Extensions;
using Address = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Address;
using Organisation = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Organisation;

// ReSharper disable ConvertToExtensionBlock

namespace Defra.WasteOrganisations.Api.Mapping;

/// <summary>
/// Maps a v2 create request to the Postgres entities, and the stored entities to the v2 response.
/// </summary>
public static class CreateOrganisationExtensions
{
    /// <summary>
    /// Builds the organisation to store from a validated request. Every string is trimmed,
    /// <c>companiesHouseNumber</c> and <c>countryIso</c> are upper-cased, <c>regulatorNation</c> is
    /// stored as its upper case code (spec 0017, Decisions), <c>postcode</c> is normalised by the
    /// rules of spec 0007, Postcodes, and a blank optional part becomes null.
    /// Items holding the same six normalised address parts share one <see cref="Address"/>, since
    /// an address is stored once (spec 0005, Shared addresses; spec 0007, Address equality); each
    /// kind of each item becomes one <see cref="OrganisationAddress"/>, in request order, holding
    /// the <see cref="Address"/> navigation so the service can re-point it at a stored row.
    /// </summary>
    /// <param name="request">The organisation, already validated.</param>
    /// <param name="organisationTypeId">The id of the <c>organisation_type</c> row of the request's code.</param>
    /// <param name="usageTypeIds">The id of the <c>address_usagetype</c> row of every kind.</param>
    /// <param name="validFrom">The <c>valid_from</c> of the organisation and of every link (spec 0014).</param>
    public static Organisation ToEntity(
        this OrganisationRequest request,
        Guid organisationTypeId,
        IReadOnlyDictionary<AddressType, Guid> usageTypeIds,
        DateOnly validFrom
    )
    {
        var organisation = new Organisation
        {
            Id = Guid.CreateVersion7(),
            Name = Normalise(request.Name),
            TradingName = Normalise(request.TradingName),
            CompaniesHouseNumber = Normalise(request.CompaniesHouseNumber)?.ToUpperInvariant(),
            // A validated request always resolves to one of the four codes (spec 0017, Decisions)
            RegulatorNation = Normalise(request.RegulatorNation)?.FindJsonValue<RegulatorNation>()!,
            OrganisationTypeId = organisationTypeId,
            ValidFrom = validFrom,
        };

        var addressesByParts = new Dictionary<AddressParts, Address>();

        foreach (var item in request.Addresses ?? [])
        {
            var candidate = item.ToEntity();
            var parts = AddressParts.Of(candidate);

            if (!addressesByParts.TryGetValue(parts, out var address))
            {
                address = candidate;
                addressesByParts.Add(parts, address);
            }

            foreach (var kind in item.AddressTypes ?? [])
            {
                if (!usageTypeIds.TryGetValue(kind, out var usageTypeId))
                    throw new InvalidOperationException($"No address_usagetype id was given for {kind.ToJsonValue()}.");

                organisation.Addresses.Add(
                    new OrganisationAddress
                    {
                        Id = Guid.CreateVersion7(),
                        OrganisationId = organisation.Id,
                        Organisation = organisation,
                        AddressId = address.Id,
                        Address = address,
                        UsageTypeId = usageTypeId,
                        ValidFrom = validFrom,
                    }
                );
            }
        }

        return organisation;
    }

    /// <summary>
    /// Builds the response from the stored organisation: one item per distinct
    /// <see cref="Address"/>, in order of first appearance among the organisation's
    /// <see cref="OrganisationAddress"/> rows, each with the kinds of its rows in that order.
    /// Needs the <see cref="Organisation.OrganisationType"/> and every
    /// <see cref="OrganisationAddress.UsageType"/> navigation set, which EF Core does when those
    /// rows are tracked by the context that saved the organisation.
    /// </summary>
    public static CreateOrganisationResponse ToResponse(this Organisation organisation)
    {
        var organisationType = organisation.OrganisationType
            ?? throw new InvalidOperationException("The organisation's OrganisationType is not loaded.");

        var addresses = organisation
            .Addresses.GroupBy(link => link.Address)
            .Select(group =>
                group.Key.ToResponse(group.Select(link => link.UsageType.Name.FromJsonValue<AddressType>()))
            )
            .ToArray();

        return new CreateOrganisationResponse
        {
            Organisation = new OrganisationResponse
            {
                Id = organisation.Id,
                Name = organisation.Name,
                TradingName = organisation.TradingName,
                CompaniesHouseNumber = organisation.CompaniesHouseNumber,
                RegulatorNation = organisation.RegulatorNation.FromJsonValue<RegulatorNation>(),
                OrganisationType = organisationType.Code,
                ValidFrom = organisation.ValidFrom,
                ValidTo = organisation.ValidTo,
                CreatedAt = AsUtc(organisation.CreatedAt),
                UpdatedAt = AsUtc(organisation.UpdatedAt),
                Addresses = addresses,
            },
        };
    }

    private static Address ToEntity(this AddressRequest item)
    {
        var countryIso = Normalise(item.CountryIso)?.ToUpperInvariant();

        return new()
        {
            Id = Guid.CreateVersion7(),
            AddressLine1 = Normalise(item.AddressLine1),
            AddressLine2 = Normalise(item.AddressLine2),
            TownOrCity = Normalise(item.TownOrCity),
            County = Normalise(item.County),
            Postcode = NormalisePostcode(item.Postcode, countryIso),
            CountryIso = countryIso,
        };
    }

    // Also the address item of the v2 read (OrganisationDetailsExtensions)
    internal static AddressResponse ToResponse(this Address address, IEnumerable<AddressType> addressTypes) =>
        new()
        {
            AddressTypes = addressTypes.ToArray(),
            AddressLine1 = address.AddressLine1,
            AddressLine2 = address.AddressLine2,
            TownOrCity = address.TownOrCity,
            County = address.County,
            Postcode = address.Postcode,
            CountryIso = address.CountryIso,
        };

    private static string? Normalise(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // A non-UK postcode keeps its punctuation, since a hyphen can be part of it (spec 0007, Decisions)
    private static string? NormalisePostcode(string? value, string? countryIso)
    {
        if (countryIso == "GB")
            return UkPostcode.TryNormalise(value, out var postcode) ? postcode : null;

        return string.IsNullOrWhiteSpace(value)
            ? null
            : string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
    }

    // Npgsql reads created_at and updated_at as UTC, and TimestampInterceptor writes UTC; the kind
    // is set explicitly so an unspecified kind is never taken as local time
    private static DateTimeOffset AsUtc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    /// <summary>
    /// The six parts that make two addresses the same, in the order the DTOs list them: compared
    /// exactly (ordinal), nulls equal, as <c>ux_address_values</c> compares them.
    /// </summary>
    private readonly record struct AddressParts(
        string? AddressLine1,
        string? AddressLine2,
        string? TownOrCity,
        string? County,
        string? Postcode,
        string? CountryIso
    )
    {
        public static AddressParts Of(Address address) =>
            new(
                address.AddressLine1,
                address.AddressLine2,
                address.TownOrCity,
                address.County,
                address.Postcode,
                address.CountryIso
            );
    }
}
