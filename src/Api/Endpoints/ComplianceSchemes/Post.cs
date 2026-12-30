using Defra.WasteOrganisations.Api.Authentication;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Mapping;
using Defra.WasteOrganisations.Api.Services;
using Defra.WasteOrganisations.Api.Utils;
using Defra.WasteOrganisations.Api.Versioning;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Defra.WasteOrganisations.Api.Endpoints.ComplianceSchemes;

public static class Post
{
    private const string Route = "/compliance-schemes";

    public static void MapComplianceSchemesPost(this IEndpointRouteBuilder app)
    {
        app.MapPost(Route, Handle)
            .WithName("CreateComplianceScheme")
            .WithTags("Compliance schemes")
            .WithSummary("Create compliance scheme")
            .WithDescription(
                "Create a compliance scheme for an operator, a service and a regulator nation. The service and the regulator nation are accepted in any case; both are returned in upper case. The operator is a stored organisation; an operatorOrganisationId that no organisation has gives 400. A scheme with the same operator, service, regulator nation and name, compared without regard to case, gives 409 with the id of the existing scheme in complianceSchemeId and in the Location header."
            )
            .Produces<CreateComplianceSchemeResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .Produces<CreateComplianceSchemeConflictResponse>(StatusCodes.Status409Conflict, "application/problem+json")
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .RequireAuthorization(PolicyNames.Write)
            .WithApiVersions(2)
            // CreateComplianceSchemeValidationFilter validates instead: the framework's validation
            // keys errors by C# names and misses some failing fields (spec 0005, Decisions)
            .DisableValidation()
            .AddEndpointFilter<CreateComplianceSchemeValidationFilter>();
    }

    [HttpPost]
    private static async Task<IResult> Handle(
        [FromBody] CreateComplianceSchemeRequest request,
        [FromServices] IComplianceSchemeService complianceSchemeService,
        [FromServices] ILondonClock londonClock,
        HttpContext httpContext,
        CancellationToken cancellationToken
    )
    {
        var result = await complianceSchemeService.CreateAsync(request.ToEntity(londonClock.Today), cancellationToken);

        return result switch
        {
            ComplianceSchemeCreated { Scheme: var created } => TypedResults.Created(
                SchemePath(created.Id),
                created.ToResponse()
            ),
            OperatorOrganisationNotFound notFound => TypedResults.ValidationProblem(notFound.ToNotFoundErrors()),
            ComplianceSchemeAlreadyExists { ExistingId: var existingId } => AlreadyExists(
                httpContext,
                SchemePath(existingId),
                existingId
            ),
            _ => throw new InvalidOperationException(
                $"Unknown create-compliance-scheme result {result.GetType().Name}"
            ),
        };
    }

    // Built from the literal route: no read endpoint is named yet (spec 0017, Decisions)
    private static string SchemePath(Guid id) => $"{Route}/{id}";

    private static ProblemHttpResult AlreadyExists(HttpContext httpContext, string location, Guid existingId)
    {
        httpContext.Response.Headers.Location = location;

        return TypedResults.Problem(
            new CreateComplianceSchemeConflictResponse
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Compliance scheme already exists",
                Detail =
                    "A compliance scheme with this operatorOrganisationId, service, regulatorNation and name already exists.",
                ComplianceSchemeId = existingId,
            }
        );
    }
}
