using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>
/// The body of <c>POST /organisations/{id}/subsidiaries/{service}</c>: the organisations to link
/// to the parent of the path as its subsidiaries in the service of the path.
/// </summary>
public record AddSubsidiariesRequest
{
    internal const string SubsidiariesMember = "subsidiaries";

    /// <summary>
    /// One or more subsidiaries, with no upper limit. An <c>organisationId</c> may appear in one
    /// item only.
    /// </summary>
    [JsonPropertyName(SubsidiariesMember)]
    [Required]
    [MinLength(1, ErrorMessage = "The {0} field must hold at least one item.")]
    public List<SubsidiaryRequest>? Subsidiaries { get; init; }
}
