using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Extensions;
using Defra.WasteOrganisations.Api.Services;
using Organisation = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Organisation;

// ReSharper disable ConvertToExtensionBlock

namespace Defra.WasteOrganisations.Api.Mapping;

/// <summary>
/// Maps a validated add-subsidiaries request to the items of
/// <see cref="ISubsidiaryService.AddAsync"/>, and its results to the response and the errors. Maps
/// the organisations of <see cref="ISubsidiaryService.GetAsync"/> to the subsidiaries response.
/// </summary>
public static class SubsidiaryExtensions
{
    /// <summary>
    /// Builds one <see cref="SubsidiaryToAdd"/> for each request item, in request order, from the
    /// trimmed and parsed <c>organisationId</c> and <c>joinerDate</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The request has not passed validation.</exception>
    public static IReadOnlyList<SubsidiaryToAdd> ToSubsidiariesToAdd(this AddSubsidiariesRequest request) =>
        (request.Subsidiaries ?? throw NotValidated())
            .Select(item => new SubsidiaryToAdd(
                item.ParseOrganisationId() ?? throw NotValidated(),
                item.ParseJoinerDate() ?? throw NotValidated()
            ))
            .ToArray();

    /// <summary>The <c>status</c> value of the wire: the member name in upper case, such as <c>CREATED</c>.</summary>
    public static string ToWireValue(this SubsidiaryStatus status) => status.ToString().ToUpperInvariant();

    /// <summary>
    /// Builds the response: one item for each <see cref="AddedSubsidiary"/>, in order, with the
    /// joiner date and the external id of its link.
    /// </summary>
    public static AddSubsidiariesResponse ToResponse(this SubsidiariesAdded result) =>
        new()
        {
            Subsidiaries = result
                .Subsidiaries.Select(added => new SubsidiaryResponse
                {
                    OrganisationId = added.Link.ChildOrganisationId,
                    JoinerDate = added.Link.ValidFrom,
                    Status = added.Status.ToWireValue(),
                    ExternalSubsidiaryId = added.Link.ExternalSubsidiaryId,
                })
                .ToArray(),
        };

    /// <summary>
    /// Builds the items of the <c>409</c> body: one for each conflict, in order, with the wire value
    /// of its reason.
    /// </summary>
    public static SubsidiaryConflictResponse[] ToConflictResponses(this SubsidiaryConflicts result) =>
        result
            .Conflicts.Select(conflict => new SubsidiaryConflictResponse
            {
                OrganisationId = conflict.OrganisationId,
                Reason = conflict.Reason.ToJsonValue(),
                ParentOrganisationId = conflict.ParentOrganisationId,
            })
            .ToArray();

    /// <summary>
    /// Builds the validation errors of <paramref name="result"/>: <c>No organisation has this id.</c>
    /// under <c>subsidiaries[i].organisationId</c> for each item of
    /// <paramref name="subsidiaries"/> whose organisation id is missing.
    /// </summary>
    /// <param name="result">The organisation ids that no organisation has.</param>
    /// <param name="subsidiaries">The request items, in request order, as passed to the service.</param>
    public static Dictionary<string, string[]> ToNotFoundErrors(
        this SubsidiaryOrganisationsNotFound result,
        IReadOnlyList<SubsidiaryToAdd> subsidiaries
    )
    {
        var missingIds = result.OrganisationIds.ToHashSet();

        return subsidiaries
            .Select((item, index) => (item.OrganisationId, index))
            .Where(item => missingIds.Contains(item.OrganisationId))
            .ToDictionary(
                item =>
                    $"{AddSubsidiariesRequest.SubsidiariesMember}[{item.index}].{SubsidiaryRequest.OrganisationIdMember}",
                _ => OrganisationNotFoundMessages
            );
    }

    /// <summary>
    /// Builds the subsidiaries response: <see cref="OrganisationDetailsExtensions.ToDetailsItem"/> of
    /// each organisation, in the order given.
    /// </summary>
    public static GetSubsidiariesResponse ToSubsidiariesResponse(this IReadOnlyList<Organisation> organisations) =>
        new() { Subsidiaries = organisations.Select(organisation => organisation.ToDetailsItem()).ToArray() };

    private static readonly string[] OrganisationNotFoundMessages = ["No organisation has this id."];

    private static InvalidOperationException NotValidated() =>
        new("The add-subsidiaries request has not passed validation.");
}
