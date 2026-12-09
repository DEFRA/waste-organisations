using System.Text.Json.Nodes;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Extensions;
using Defra.WasteOrganisations.Api.Mapping;
using Defra.WasteOrganisations.Api.Services;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Defra.WasteOrganisations.Api.Endpoints.Organisations.Subsidiaries;

/// <summary>
/// Adds to the <c>POST /organisations/{id}/subsidiaries/{service}</c> schemas what the OpenAPI
/// package cannot read from the DTOs: the formats of the members bound as strings, the
/// <c>minItems</c> of <c>subsidiaries</c>, and the values of <c>status</c> and of the <c>reason</c>
/// of a <c>409</c> item (spec 0010).
/// It also gives the <c>service</c> values to every path parameter on the <c>wasteService</c>
/// constraint, such as that of <c>GET /organisations/{id}/subsidiaries/{service}</c>
/// (spec 0012, OpenAPI).
/// </summary>
public class AddSubsidiariesSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        var property = context.JsonPropertyInfo;

        if (property?.DeclaringType == typeof(SubsidiaryRequest))
        {
            switch (property.Name)
            {
                case SubsidiaryRequest.OrganisationIdMember:
                    schema.Format = "uuid";
                    break;
                case SubsidiaryRequest.JoinerDateMember:
                    schema.Format = "date";
                    break;
            }
        }
        else if (
            property?.DeclaringType == typeof(AddSubsidiariesRequest)
            && property.Name == AddSubsidiariesRequest.SubsidiariesMember
        )
        {
            schema.MinItems ??= 1;
        }
        else if (
            property?.DeclaringType == typeof(SubsidiaryResponse)
            && property.Name == SubsidiaryResponse.StatusMember
        )
        {
            schema.Enum = [.. Enum.GetValues<SubsidiaryStatus>().Select(s => JsonValue.Create(s.ToWireValue()))];
        }
        else if (
            property?.DeclaringType == typeof(SubsidiaryConflictResponse)
            && property.Name == SubsidiaryConflictResponse.ReasonMember
        )
        {
            schema.Enum =
            [
                .. Enum.GetValues<SubsidiaryConflictReason>().Select(r => JsonValue.Create(r.ToJsonValue())),
            ];
        }
        else if (
            context.ParameterDescription?.RouteInfo?.Constraints?.OfType<WasteServiceRouteConstraint>().Any() == true
        )
        {
            schema.Enum = [.. WasteServiceCodes.All.Select(code => JsonValue.Create(code))];
        }

        return Task.CompletedTask;
    }
}
