using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>
/// The body of <c>POST /compliance-schemes</c>: the compliance scheme to create, wrapped in an
/// envelope.
/// </summary>
public record CreateComplianceSchemeRequest
{
    internal const string ComplianceSchemeMember = "complianceScheme";

    /// <summary>The compliance scheme to create.</summary>
    [JsonPropertyName(ComplianceSchemeMember)]
    [Required]
    public ComplianceSchemeRequest? ComplianceScheme { get; init; }
}
