using Defra.WasteOrganisations.Api.Authentication;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Mapping;
using Defra.WasteOrganisations.Api.Services;
using Defra.WasteOrganisations.Api.Versioning;
using Microsoft.AspNetCore.Mvc;

namespace Defra.WasteOrganisations.Api.Endpoints.Organisations;

public static class BulkGet
{
    public static void MapOrganisationsBulkGet(this IEndpointRouteBuilder app)
    {
        app.MapPost("/organisations/bulk-get", Handle)
            .WithName("BulkGetOrganisations")
            .WithTags("Organisations")
            .WithSummary("Get organisations by id")
            .WithDescription(
                "Returns the stored organisations with the given ids, each as GET /organisations/{id} returns it, in ascending id order. An id sent more than once gives one organisation. An id that no organisation has gives 400 under its item, and no organisation is returned."
            )
            .Produces<BulkGetOrganisationsResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .RequireAuthorization(PolicyNames.Read)
            .WithApiVersions(2)
            // BulkGetOrganisationsValidationFilter validates instead: the framework's validation keys
            // errors by C# names and misses some failing fields (spec 0005, Decisions)
            .DisableValidation()
            .AddEndpointFilter<BulkGetOrganisationsValidationFilter>();
    }

    [HttpPost]
    private static async Task<IResult> Handle(
        [FromBody] BulkGetOrganisationsRequest request,
        [FromServices] IPostgresOrganisationService organisationService,
        CancellationToken cancellationToken
    )
    {
        var organisationIds = request.ParseOrganisationIds();

        var result = await organisationService.BulkGetAsync(organisationIds, cancellationToken);

        return result switch
        {
            OrganisationsFound found => TypedResults.Ok(found.Organisations.ToBulkGetResponse()),
            OrganisationsNotFound notFound => TypedResults.ValidationProblem(
                notFound.ToNotFoundErrors(organisationIds)
            ),
            _ => throw new InvalidOperationException($"Unknown bulk-get result {result.GetType().Name}"),
        };
    }
}
