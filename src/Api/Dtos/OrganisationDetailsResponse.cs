using System.Text.Json.Serialization;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>
/// A stored organisation with its current addresses. Null members are omitted rather than written
/// as null, so consumers must treat an absent member as null.
/// </summary>
public record OrganisationDetailsResponse : OrganisationResponseBase
{
    /// <summary>The organisation type code; absent when the organisation has no type.</summary>
    [JsonPropertyName("organisationType")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OrganisationType { get; init; }

    /// <summary>
    /// The date this version of the organisation stopped being valid; absent while it is current.
    /// A calendar date in the form <c>YYYY-MM-DD</c>.
    /// </summary>
    [JsonPropertyName("validTo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? ValidTo { get; init; }

    /// <summary>
    /// One item per current address, carrying every kind it currently is for the organisation; an
    /// empty array when there is none. The order of the items, and of the kinds within an item, is
    /// not guaranteed.
    /// </summary>
    [JsonPropertyName("addresses")]
    public required AddressResponse[] Addresses { get; init; }
}
