using Defra.WasteOrganisations.Api.Endpoints.ComplianceSchemes;
using Defra.WasteOrganisations.Api.Endpoints.Organisations;
using Defra.WasteOrganisations.Api.Endpoints.Organisations.Registrations;
using Defra.WasteOrganisations.Api.Endpoints.Organisations.Subsidiaries;

namespace Defra.WasteOrganisations.Api.Endpoints;

public static class Endpoints
{
    public static void MapApiEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapOrganisationsSearch();
        app.MapOrganisationsGet();
        app.MapOrganisationsPut();

        app.MapRegistrationsPut();
        app.MapRegistrationsDelete();

        app.MapOrganisationsPost();
        app.MapOrganisationsGetDetails();
        app.MapOrganisationsBulkGet();

        app.MapSubsidiariesPost();
        app.MapSubsidiariesGet();

        app.MapComplianceSchemesPost();
    }
}
