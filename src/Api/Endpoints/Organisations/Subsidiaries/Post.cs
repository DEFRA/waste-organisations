using Defra.WasteOrganisations.Api.Authentication;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Mapping;
using Defra.WasteOrganisations.Api.Services;
using Defra.WasteOrganisations.Api.Versioning;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Defra.WasteOrganisations.Api.Endpoints.Organisations.Subsidiaries;

public static class Post
{
    public static void MapSubsidiariesPost(this IEndpointRouteBuilder app)
    {
        app.MapPost("/organisations/{id:guid}/subsidiaries/{service:wasteService}", Handle)
            .WithName("AddSubsidiaries")
            .WithTags("Subsidiaries")
            .WithSummary("Add subsidiaries to organisation")
            .WithDescription(
                "Link stored organisations to the parent organisation of the path as its subsidiaries in the waste service of the path, with each joinerDate as the start of its link. An unknown parent or service gives 404. An organisationId that no organisation has gives 400 under its item. A subsidiary linked to another parent is moved. Its links that overlap the joinerDate end on the joinerDate, or on their own start when that is later. A parent that is a subsidiary (PARENT_IS_SUBSIDIARY) or a subsidiary that is a parent (SUBSIDIARY_IS_PARENT) gives 409."
            )
            .Produces<AddSubsidiariesResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status404NotFound)
            .Produces<AddSubsidiariesConflictResponse>(StatusCodes.Status409Conflict, "application/problem+json")
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .RequireAuthorization(PolicyNames.Write)
            .WithApiVersions(2)
            // AddSubsidiariesValidationFilter validates instead: the framework's validation keys
            // errors by C# names and misses some failing fields (spec 0005, Decisions)
            .DisableValidation()
            .AddEndpointFilter<AddSubsidiariesValidationFilter>();
    }

    [HttpPost]
    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromRoute] string service,
        [FromBody] AddSubsidiariesRequest request,
        [FromServices] ISubsidiaryService subsidiaryService,
        CancellationToken cancellationToken
    )
    {
        var serviceCode = WasteServiceCodes.Find(service)
            ?? throw new InvalidOperationException(
                $"The route constraint {WasteServiceRouteConstraint.Name} did not run."
            );
        var subsidiaries = request.ToSubsidiariesToAdd();

        var result = await subsidiaryService.AddAsync(id, serviceCode, subsidiaries, cancellationToken);

        return result switch
        {
            SubsidiariesAdded added => TypedResults.Created((string?)null, added.ToResponse()),
            ParentOrganisationNotFound => TypedResults.NotFound(),
            SubsidiaryOrganisationsNotFound notFound => TypedResults.ValidationProblem(
                notFound.ToNotFoundErrors(subsidiaries)
            ),
            SubsidiaryConflicts conflicts => Conflict(conflicts),
            _ => throw new InvalidOperationException($"Unknown add-subsidiaries result {result.GetType().Name}"),
        };
    }

    private static ProblemHttpResult Conflict(SubsidiaryConflicts conflicts) =>
        TypedResults.Problem(
            new AddSubsidiariesConflictResponse
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Subsidiaries cannot be added",
                Detail = "One or more subsidiaries cannot be added to this organisation.",
                Subsidiaries = conflicts.ToConflictResponses(),
            }
        );
}
