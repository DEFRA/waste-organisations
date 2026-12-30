using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Services;
using Organisation = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Organisation;

// ReSharper disable ConvertToExtensionBlock

namespace Defra.WasteOrganisations.Api.Mapping;

/// <summary>
/// Maps the results of <see cref="IPostgresOrganisationService.BulkGetAsync"/> to the bulk-get
/// response and the errors.
/// </summary>
public static class BulkGetOrganisationsExtensions
{
    /// <summary>
    /// Builds the bulk-get response: <see cref="OrganisationDetailsExtensions.ToDetailsItem"/> of
    /// each organisation, in the order given.
    /// </summary>
    public static BulkGetOrganisationsResponse ToBulkGetResponse(this IReadOnlyList<Organisation> organisations) =>
        new() { Organisations = organisations.Select(organisation => organisation.ToDetailsItem()).ToArray() };

    /// <summary>
    /// Builds the validation errors of <paramref name="result"/>: the not-found message
    /// under <c>organisationIds[i]</c> for each position of <paramref name="organisationIds"/> that
    /// holds a missing id.
    /// </summary>
    /// <param name="result">The organisation ids that no organisation has.</param>
    /// <param name="organisationIds">The parsed request ids, in request order.</param>
    public static Dictionary<string, string[]> ToNotFoundErrors(
        this OrganisationsNotFound result,
        IReadOnlyList<Guid> organisationIds
    )
    {
        var missingIds = result.OrganisationIds.ToHashSet();

        return organisationIds
            .Select((organisationId, index) => (organisationId, index))
            .Where(item => missingIds.Contains(item.organisationId))
            .ToDictionary(
                item => $"{BulkGetOrganisationsRequest.OrganisationIdsMember}[{item.index}]",
                _ => OrganisationNotFoundMessages
            );
    }

    private static readonly string[] OrganisationNotFoundMessages = ["No organisation has this id."];
}
