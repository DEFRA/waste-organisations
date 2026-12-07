using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Defra.WasteOrganisations.Api.Endpoints;

/// <summary>
/// Documents the <c>traceId</c> member of every problem details schema of the v2 document. The
/// framework adds it to every problem details body, but as an extension member, so the generator
/// never lists it (spec 0011, OpenAPI).
/// </summary>
public class ProblemDetailsTraceIdSchemaTransformer : IOpenApiSchemaTransformer
{
    public const string Description =
        "The id to search for as `trace.id` in the Core Delivery Platform (CDP) logs: the value of the "
        + "`x-cdp-request-id` header that CDP adds to each request. When the request has no such header, "
        + "it is an id that the API creates, which is not in the logs.";

    public Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        // A member of a problem details type has a property; only the type's own schema gets traceId
        if (context.JsonPropertyInfo is null && context.JsonTypeInfo.Type.IsAssignableTo(typeof(ProblemDetails)))
        {
            schema.Properties ??= new Dictionary<string, IOpenApiSchema>();
            schema.Properties["traceId"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Description = Description,
            };
        }

        return Task.CompletedTask;
    }
}
