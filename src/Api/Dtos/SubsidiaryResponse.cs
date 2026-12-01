using System.Text.Json.Serialization;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>
/// The current link of one request item to the parent, and what the call did to it. Null members
/// are omitted rather than written as null.
/// </summary>
public record SubsidiaryResponse
{
    internal const string StatusMember = "status";

    /// <summary>The id of the organisation that is the subsidiary.</summary>
    [JsonPropertyName("organisationId")]
    public required Guid OrganisationId { get; init; }

    /// <summary>The date the subsidiary joined the parent: the start of its current link.</summary>
    [JsonPropertyName("joinerDate")]
    public required DateOnly JoinerDate { get; init; }

    /// <summary>What the call did to the link, such as <c>CREATED</c>.</summary>
    [JsonPropertyName(StatusMember)]
    public required string Status { get; init; }

    /// <summary>The id another system gives the link; absent when the link has none.</summary>
    [JsonPropertyName("externalSubsidiaryId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExternalSubsidiaryId { get; init; }
}
