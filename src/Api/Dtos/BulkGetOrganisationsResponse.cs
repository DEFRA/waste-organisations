using System.Text.Json.Serialization;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>The body of a <c>200</c> from <c>POST /organisations/bulk-get</c>.</summary>
public record BulkGetOrganisationsResponse
{
    /// <summary>The organisations with the requested ids, once each, in ascending id order.</summary>
    [JsonPropertyName("organisations")]
    public required OrganisationDetailsResponse[] Organisations { get; init; }
}
