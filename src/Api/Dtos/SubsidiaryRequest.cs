using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>
/// A stored organisation to link to the parent as a subsidiary, and the date it joined the parent.
/// Both values are bound as strings, so a value in the wrong format is a validation error under its
/// JSON path and not an unreadable body.
/// </summary>
public record SubsidiaryRequest
{
    // The JSON member names, shared by the attributes and the validation rules so an error key or
    // message cannot name a member the wire does not have
    internal const string OrganisationIdMember = "organisationId";
    internal const string JoinerDateMember = "joinerDate";

    /// <summary>
    /// The id of a stored organisation, as a GUID, which becomes the subsidiary. Must not be the
    /// <c>id</c> of the path.
    /// </summary>
    [JsonPropertyName(OrganisationIdMember)]
    [Required]
    public string? OrganisationId { get; init; }

    /// <summary>
    /// The date the subsidiary joined the parent, as a calendar date in the form <c>YYYY-MM-DD</c>,
    /// stored as the start of the link. No range is checked.
    /// </summary>
    [JsonPropertyName(JoinerDateMember)]
    [Required]
    public string? JoinerDate { get; init; }
}
