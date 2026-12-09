using System.Text.Json.Serialization;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>The body of a <c>200</c> from the v2 <c>GET /organisations/{id}/subsidiaries/{service}</c>.</summary>
public record GetSubsidiariesResponse
{
    /// <summary>
    /// The direct subsidiaries of the organisation in the service, in ascending <c>id</c> order;
    /// empty when it has none.
    /// </summary>
    [JsonPropertyName("subsidiaries")]
    public required OrganisationDetailsResponse[] Subsidiaries { get; init; }
}
