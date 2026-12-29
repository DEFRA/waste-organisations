using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Extensions;

// ReSharper disable ConvertToExtensionBlock

namespace Defra.WasteOrganisations.Api.Mapping;

/// <summary>Maps a validated create-compliance-scheme request to the entity to store.</summary>
public static class ComplianceSchemeExtensions
{
    /// <summary>
    /// Builds the compliance scheme to store (spec 0017, Persistence): a UUIDv7 id, the trimmed
    /// name, the parsed operator id, and the service and the nation as their upper case codes, so
    /// <c>rpd</c> is stored as <c>RPD</c> and <c>gb-eng</c> as <c>GB-ENG</c>.
    /// </summary>
    /// <param name="request">The request, already validated.</param>
    /// <param name="validFrom">The <c>valid_from</c> of the scheme.</param>
    /// <exception cref="InvalidOperationException">The request has not passed validation.</exception>
    public static ComplianceScheme ToEntity(this CreateComplianceSchemeRequest request, DateOnly validFrom)
    {
        var scheme = request.ComplianceScheme ?? throw NotValidated();

        return new ComplianceScheme
        {
            Id = Guid.CreateVersion7(),
            Name = scheme.Name?.Trim() ?? throw NotValidated(),
            OperatorOrganisationId = scheme.ParseOperatorOrganisationId() ?? throw NotValidated(),
            Service = WasteServiceCodes.Find(scheme.Service?.Trim()) ?? throw NotValidated(),
            RegulatorNation = scheme.RegulatorNation?.Trim().FindJsonValue<RegulatorNation>() ?? throw NotValidated(),
            ValidFrom = validFrom,
        };
    }

    private static InvalidOperationException NotValidated() =>
        new("The create-compliance-scheme request has not passed validation.");
}
