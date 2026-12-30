namespace Defra.WasteOrganisations.Api.Dtos.Validation;

/// <summary>
/// Validates a <see cref="BulkGetOrganisationsRequest"/> and returns every error keyed by the JSON
/// path of the failing member, such as <c>organisationIds[1]</c>, ready for
/// <c>TypedResults.ValidationProblem</c>. A request over the item limit gets the
/// <c>organisationIds</c> error only, and its items are not validated.
/// </summary>
public static class BulkGetOrganisationsRequestValidator
{
    public static Dictionary<string, string[]> Validate(BulkGetOrganisationsRequest request)
    {
        var errors = new Dictionary<string, List<string>>();

        JsonPathValidator.ValidateNode(request, "", errors);

        // An oversized request costs no per-item work (spec 0015, Decisions)
        if (request.OrganisationIds?.Count > BulkGetOrganisationsRequest.MaxOrganisationIds)
            return JsonPathValidator.ToResult(errors);

        var organisationIds = request.OrganisationIds ?? [];

        for (var index = 0; index < organisationIds.Count; index++)
        {
            var path = $"{BulkGetOrganisationsRequest.OrganisationIdsMember}[{index}]";
            var organisationId = organisationIds[index];

            if (string.IsNullOrWhiteSpace(organisationId))
                JsonPathValidator.Add(errors, path, "The organisation id is required.");
            else if (BulkGetOrganisationsRequest.ParseOrganisationId(organisationId) is null)
                JsonPathValidator.Add(errors, path, "The organisation id must be a GUID.");
        }

        return JsonPathValidator.ToResult(errors);
    }
}
