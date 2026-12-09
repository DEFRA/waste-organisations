using Defra.WasteOrganisations.Api.Authentication;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Mapping;
using Defra.WasteOrganisations.Api.Services;
using Defra.WasteOrganisations.Api.Versioning;
using Microsoft.AspNetCore.Mvc;

namespace Defra.WasteOrganisations.Api.Endpoints.Organisations.Subsidiaries;

public static class Get
{
    public static void MapSubsidiariesGet(this IEndpointRouteBuilder app)
    {
        app.MapGet("/organisations/{id:guid}/subsidiaries/{service:wasteService}", Handle)
            .WithName("GetSubsidiaries")
            .WithTags("Subsidiaries")
            .WithSummary("Get subsidiaries of organisation")
            .WithDescription(
                "Returns the direct subsidiaries of the organisation of the path in the waste service of the path. A subsidiary is returned only while its link is active: its joinerDate is today or earlier, and the link has no end date or an end date later than today, where today is the calendar date in London."
            )
            .Produces<GetSubsidiariesResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .RequireAuthorization(PolicyNames.Read)
            .WithApiVersions(2);
    }

    [HttpGet]
    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromRoute] string service,
        [FromServices] ISubsidiaryService subsidiaryService,
        CancellationToken cancellationToken
    )
    {
        var serviceCode = WasteServiceCodes.Find(service)
            ?? throw new InvalidOperationException(
                $"The route constraint {WasteServiceRouteConstraint.Name} did not run."
            );

        var subsidiaries = await subsidiaryService.GetAsync(id, serviceCode, cancellationToken);

        return subsidiaries is null ? TypedResults.NotFound() : TypedResults.Ok(subsidiaries.ToSubsidiariesResponse());
    }
}
