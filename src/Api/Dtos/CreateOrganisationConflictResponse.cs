using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>
/// Problem details for a Companies House number that is already stored, with the id of the
/// organisation that has it.
/// </summary>
/// <remarks>
/// A type of its own, rather than an extension of <see cref="ProblemDetails"/>, so that the v2
/// OpenAPI document describes <c>organisationId</c> (spec 0008; spec 0010, Decisions, "Typed
/// <c>409</c> bodies").
/// </remarks>
public class CreateOrganisationConflictResponse : ProblemDetails
{
    /// <summary>The id of the stored organisation that has the Companies House number.</summary>
    [JsonPropertyName("organisationId")]
    public required Guid OrganisationId { get; init; }
}
