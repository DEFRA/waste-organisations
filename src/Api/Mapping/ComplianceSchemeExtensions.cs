using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Extensions;
using Defra.WasteOrganisations.Api.Services;

// ReSharper disable ConvertToExtensionBlock

namespace Defra.WasteOrganisations.Api.Mapping;

/// <summary>
/// Maps a validated create-compliance-scheme request to the entity to store, and the results of
/// <see cref="IComplianceSchemeService.CreateAsync"/> to the response and the errors.
/// </summary>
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

    /// <summary>
    /// Builds the <c>201</c> body from the stored scheme: its five members as stored, and none of
    /// its dates (spec 0017, Decisions, "Response members").
    /// </summary>
    public static CreateComplianceSchemeResponse ToResponse(this ComplianceScheme scheme) =>
        new()
        {
            ComplianceScheme = new ComplianceSchemeResponse
            {
                Id = scheme.Id,
                Name = scheme.Name,
                OperatorOrganisationId = scheme.OperatorOrganisationId,
                Service = scheme.Service,
                RegulatorNation = scheme.RegulatorNation.FromJsonValue<RegulatorNation>(),
            },
        };

    /// <summary>
    /// Builds the validation errors of <paramref name="result"/>: <c>No organisation has this id.</c>
    /// under <c>complianceScheme.operatorOrganisationId</c>, the pattern of spec 0010.
    /// </summary>
    public static Dictionary<string, string[]> ToNotFoundErrors(this OperatorOrganisationNotFound result) =>
        new()
        {
            [
                $"{CreateComplianceSchemeRequest.ComplianceSchemeMember}.{ComplianceSchemeRequest.OperatorOrganisationIdMember}"
            ] = ["No organisation has this id."],
        };

    private static InvalidOperationException NotValidated() =>
        new("The create-compliance-scheme request has not passed validation.");
}
