using System.Text.Json.Serialization;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>
/// The body of a <c>201</c> from <c>POST /organisations/{id}/subsidiaries/{service}</c>: one item
/// for each item of the request, in request order.
/// </summary>
public record AddSubsidiariesResponse
{
    /// <summary>The current link of each subsidiary of the request.</summary>
    [JsonPropertyName("subsidiaries")]
    public required SubsidiaryResponse[] Subsidiaries { get; init; }
}
