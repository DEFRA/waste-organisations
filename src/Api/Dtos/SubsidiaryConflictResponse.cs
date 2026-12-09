using System.Text.Json.Serialization;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>
/// One request item of a <c>409</c> from <c>POST /organisations/{id}/subsidiaries/{service}</c>, and
/// why it cannot be added. Null members are omitted rather than written as null.
/// </summary>
public record SubsidiaryConflictResponse
{
    internal const string ReasonMember = "reason";

    /// <summary>The id of the organisation that cannot be added as a subsidiary.</summary>
    [JsonPropertyName("organisationId")]
    public required Guid OrganisationId { get; init; }

    /// <summary>Why it cannot be added: <c>HAS_ANOTHER_PARENT</c>, <c>PARENT_IS_SUBSIDIARY</c> or <c>SUBSIDIARY_IS_PARENT</c>.</summary>
    [JsonPropertyName(ReasonMember)]
    public required string Reason { get; init; }

    /// <summary>The other parent of the subsidiary for <c>HAS_ANOTHER_PARENT</c>, or the parent of the parent for <c>PARENT_IS_SUBSIDIARY</c>; otherwise absent.</summary>
    [JsonPropertyName("parentOrganisationId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ParentOrganisationId { get; init; }
}
