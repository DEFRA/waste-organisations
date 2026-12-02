using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Dtos.Validation;

namespace Defra.WasteOrganisations.Api.Endpoints.Organisations.Subsidiaries;

/// <summary>
/// Runs <see cref="AddSubsidiariesRequestValidator"/> on the bound body of
/// <c>POST /organisations/{id}/subsidiaries/{service}</c>, with the parent id of the path, and
/// returns validation problem details keyed by JSON path when it fails, so the handler only sees
/// a valid request. The route disables the framework's minimal API validation, which cannot
/// produce these keys (spec 0005, Decisions, <c>400</c> shape).
/// </summary>
public sealed class AddSubsidiariesValidationFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.Arguments.OfType<AddSubsidiariesRequest>().Single();
        var parentId = context.Arguments.OfType<Guid>().Single();
        var errors = AddSubsidiariesRequestValidator.Validate(request, parentId);

        if (errors.Count > 0)
            return TypedResults.ValidationProblem(errors);

        return await next(context);
    }
}
