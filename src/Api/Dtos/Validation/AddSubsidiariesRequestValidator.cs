namespace Defra.WasteOrganisations.Api.Dtos.Validation;

/// <summary>
/// Validates an <see cref="AddSubsidiariesRequest"/> for the parent organisation of the path and
/// returns every error keyed by the JSON path of the failing member, such as
/// <c>subsidiaries[1].joinerDate</c>, ready for <c>TypedResults.ValidationProblem</c>.
/// </summary>
public static class AddSubsidiariesRequestValidator
{
    public static Dictionary<string, string[]> Validate(AddSubsidiariesRequest request, Guid parentId)
    {
        var errors = new Dictionary<string, List<string>>();

        JsonPathValidator.ValidateNode(request, "", errors);

        var subsidiaries = request.Subsidiaries ?? [];
        var earlierIds = new HashSet<Guid>();

        for (var index = 0; index < subsidiaries.Count; index++)
        {
            var path = $"{AddSubsidiariesRequest.SubsidiariesMember}[{index}]";

            if (subsidiaries[index] is not { } subsidiary)
            {
                JsonPathValidator.Add(errors, path, "The subsidiary must not be null.");
                continue;
            }

            JsonPathValidator.ValidateNode(subsidiary, path, errors);

            if (subsidiary.ParseOrganisationId() is not { } organisationId)
                continue;

            var organisationIdPath = $"{path}.{SubsidiaryRequest.OrganisationIdMember}";

            if (organisationId == parentId)
                JsonPathValidator.Add(
                    errors,
                    organisationIdPath,
                    $"The {SubsidiaryRequest.OrganisationIdMember} field must not be the id of the parent organisation."
                );

            if (!earlierIds.Add(organisationId))
                JsonPathValidator.Add(
                    errors,
                    organisationIdPath,
                    $"The {SubsidiaryRequest.OrganisationIdMember} field must not repeat an earlier item."
                );
        }

        return JsonPathValidator.ToResult(errors);
    }
}
