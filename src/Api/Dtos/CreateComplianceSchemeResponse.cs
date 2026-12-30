using System.Text.Json.Serialization;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>
/// The body of a <c>201</c> from <c>POST /compliance-schemes</c>: the stored compliance scheme, in
/// the same envelope as the request.
/// </summary>
public record CreateComplianceSchemeResponse
{
    /// <summary>The stored compliance scheme.</summary>
    [JsonPropertyName("complianceScheme")]
    public required ComplianceSchemeResponse ComplianceScheme { get; init; }
}
