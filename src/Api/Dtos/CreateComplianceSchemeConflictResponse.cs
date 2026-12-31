using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>
/// Problem details for a compliance scheme that is already stored, with the id of the stored
/// scheme.
/// </summary>
/// <remarks>
/// A type of its own, rather than an extension of <see cref="ProblemDetails"/>, so that the v2
/// OpenAPI document describes <c>complianceSchemeId</c> (spec 0017, The 409 response).
/// </remarks>
public class CreateComplianceSchemeConflictResponse : ProblemDetails
{
    /// <summary>The id of the stored scheme that holds the same four values.</summary>
    [JsonPropertyName("complianceSchemeId")]
    public required Guid ComplianceSchemeId { get; init; }
}
