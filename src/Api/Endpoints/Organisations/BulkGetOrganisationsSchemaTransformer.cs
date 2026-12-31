using Defra.WasteOrganisations.Api.Dtos;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Defra.WasteOrganisations.Api.Endpoints.Organisations;

/// <summary>
/// Adds to the <c>POST /organisations/bulk-get</c> request schema what the OpenAPI package cannot
/// read from the DTO: the <c>minItems</c> of <c>organisationIds</c> and its items as non-null
/// <c>uuid</c> strings (spec 0018, OpenAPI).
/// </summary>
public class BulkGetOrganisationsSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        var property = context.JsonPropertyInfo;

        if (
            property?.DeclaringType == typeof(BulkGetOrganisationsRequest)
            && property.Name == BulkGetOrganisationsRequest.OrganisationIdsMember
        )
        {
            schema.MinItems ??= 1;
            schema.Items = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" };
        }

        return Task.CompletedTask;
    }
}
