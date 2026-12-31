using System.Text.Json.Nodes;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Extensions;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Defra.WasteOrganisations.Api.Endpoints.ComplianceSchemes;

/// <summary>
/// Adds to the <c>POST /compliance-schemes</c> schemas what the OpenAPI package cannot read from
/// the DTOs: the format of <c>operatorOrganisationId</c>, bound as a string, and the values of
/// <c>service</c> and <c>regulatorNation</c>, checked by validation attributes (spec 0017, OpenAPI).
/// </summary>
public class CreateComplianceSchemeSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        var property = context.JsonPropertyInfo;

        if (property?.DeclaringType == typeof(ComplianceSchemeRequest))
        {
            switch (property.Name)
            {
                case ComplianceSchemeRequest.OperatorOrganisationIdMember:
                    schema.Format = "uuid";
                    break;
                case ComplianceSchemeRequest.ServiceMember:
                    schema.Enum = WasteServiceCodeValues();
                    break;
                case ComplianceSchemeRequest.RegulatorNationMember:
                    schema.Enum = [.. Enum.GetValues<RegulatorNation>().Select(n => JsonValue.Create(n.ToJsonValue()))];
                    break;
            }
        }
        else if (
            property?.DeclaringType == typeof(ComplianceSchemeResponse)
            && property.Name == ComplianceSchemeResponse.ServiceMember
        )
        {
            schema.Enum = WasteServiceCodeValues();
        }

        return Task.CompletedTask;
    }

    private static List<JsonNode> WasteServiceCodeValues() =>
        [.. WasteServiceCodes.All.Select(code => JsonValue.Create(code))];
}
