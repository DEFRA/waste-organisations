using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>
/// The body of <c>POST /organisations/bulk-get</c>: the ids of the stored organisations to return.
/// Each id is bound as a string, so a value that is not a GUID is a validation error under its JSON
/// path and not an unreadable body.
/// </summary>
public record BulkGetOrganisationsRequest
{
    internal const string OrganisationIdsMember = "organisationIds";
    internal const int MaxOrganisationIds = 100;

    /// <summary>
    /// One to 100 organisation ids, as GUIDs. A repeated id is returned once.
    /// </summary>
    [JsonPropertyName(OrganisationIdsMember)]
    [Required]
    [MinLength(1, ErrorMessage = "The {0} field must hold at least one item.")]
    [MaxLength(MaxOrganisationIds, ErrorMessage = "The {0} field must hold at most {1} items.")]
    public List<string?>? OrganisationIds { get; init; }

    internal static Guid? ParseOrganisationId(string? organisationId) =>
        Guid.TryParse(organisationId?.Trim(), out var id) ? id : null;

    /// <summary>
    /// The ids of a request that <see cref="Validation.BulkGetOrganisationsRequestValidator"/> has
    /// accepted, in the order sent.
    /// </summary>
    public IReadOnlyList<Guid> ParseOrganisationIds()
    {
        if (OrganisationIds is null)
            throw new InvalidOperationException("The request has no organisation ids.");

        return
        [
            .. OrganisationIds.Select(organisationId =>
                ParseOrganisationId(organisationId)
                ?? throw new InvalidOperationException("The request holds an organisation id that is not a GUID.")
            ),
        ];
    }
}
