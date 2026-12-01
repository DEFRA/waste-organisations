namespace Defra.WasteOrganisations.Api.Dtos.Validation;

/// <summary>
/// Validates a <see cref="CreateOrganisationRequest"/> and returns every error keyed by the JSON
/// path of the failing member, such as <c>organisation.addresses[1].postcode</c>, ready for
/// <c>TypedResults.ValidationProblem</c>.
/// </summary>
public static class CreateOrganisationRequestValidator
{
    public static Dictionary<string, string[]> Validate(CreateOrganisationRequest request)
    {
        var errors = new Dictionary<string, List<string>>();

        JsonPathValidator.ValidateNode(request, "", errors);

        if (request.Organisation is { } organisation)
        {
            var organisationPath = CreateOrganisationRequest.OrganisationMember;
            JsonPathValidator.ValidateNode(organisation, organisationPath, errors);

            var addresses = organisation.Addresses ?? [];

            for (var index = 0; index < addresses.Count; index++)
            {
                var path = $"{organisationPath}.{OrganisationRequest.AddressesMember}[{index}]";

                if (addresses[index] is { } address)
                    JsonPathValidator.ValidateNode(address, path, errors);
                else
                    JsonPathValidator.Add(errors, path, "The address must not be null.");
            }
        }

        return JsonPathValidator.ToResult(errors);
    }
}
