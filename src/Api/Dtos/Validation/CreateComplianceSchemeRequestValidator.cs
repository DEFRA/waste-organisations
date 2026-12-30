namespace Defra.WasteOrganisations.Api.Dtos.Validation;

/// <summary>
/// Validates a <see cref="CreateComplianceSchemeRequest"/> and returns every error keyed by the
/// JSON path of the failing member, such as <c>complianceScheme.service</c>, ready for
/// <c>TypedResults.ValidationProblem</c>.
/// </summary>
public static class CreateComplianceSchemeRequestValidator
{
    public static Dictionary<string, string[]> Validate(CreateComplianceSchemeRequest request)
    {
        var errors = new Dictionary<string, List<string>>();

        JsonPathValidator.ValidateNode(request, "", errors);

        if (request.ComplianceScheme is { } scheme)
            JsonPathValidator.ValidateNode(scheme, CreateComplianceSchemeRequest.ComplianceSchemeMember, errors);

        return JsonPathValidator.ToResult(errors);
    }
}
